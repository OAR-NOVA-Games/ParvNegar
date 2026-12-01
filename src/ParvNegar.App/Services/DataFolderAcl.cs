using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using ParvNegar.Application.Security;

namespace ParvNegar.App.Services
{
    /// <summary>Result of inspecting the data root's DACL (SESSION-SECURITY.md §7).</summary>
    public sealed class AclReport
    {
        public bool Exists;
        public bool IsReparsePoint;
        /// <summary>The DACL inherits from the parent (for %ProgramData% that means every local user may read).</summary>
        public bool InheritsFromParent;
        /// <summary>Allow entries for Everyone, Users, Authenticated Users, Interactive, Guests or Anonymous.</summary>
        public List<string> BroadAccess = new List<string>();
        /// <summary>The current Windows account has read, write and delete access (allow entries, no deny entry).</summary>
        public bool CurrentUserHasAccess;
        /// <summary>The local "ParvNegar Users" group exists on this PC but the root has no Modify entry for it.</summary>
        public bool UsersGroupMissing;
        /// <summary>Owner of the root (SID string).</summary>
        public string OwnerSid;
        /// <summary>The root is owned by a standard Windows account other than the current one (it could re-grant access).</summary>
        public bool UnapprovedOwner;
        /// <summary>Allow entries outside the policy (root or a subfolder) as "path|sid|rights". Never removed automatically.</summary>
        public List<string> UnapprovedAccess = new List<string>();
        public string Error;

        public bool IsSecure => Exists && Error == null && !IsReparsePoint && !InheritsFromParent && BroadAccess.Count == 0 && CurrentUserHasAccess && !UsersGroupMissing
                                && !UnapprovedOwner && UnapprovedAccess.Count == 0;

        public override string ToString()
            => !Exists ? "missing" : Error != null ? "error " + Error
             : "reparse=" + IsReparsePoint + " inherits=" + InheritsFromParent + " broad=[" + string.Join(",", BroadAccess) + "] access=" + CurrentUserHasAccess + " groupMissing=" + UsersGroupMissing
               + " owner=" + OwnerSid + " unapprovedOwner=" + UnapprovedOwner + " unapproved=[" + string.Join(",", UnapprovedAccess) + "]";
    }

    /// <summary>
    /// Inaccessible: this Windows account may not read the folder or its ACL (for example it is not a member of
    /// "ParvNegar Users"). InUse: the root needs narrowing but another ParvNegar process holds the data-root lock.
    /// </summary>
    public enum AclOutcome { Created, Secure, Repaired, Insecure, Unsafe, Inaccessible, InUse }

    /// <summary>
    /// Data-folder ACL policy (SESSION-SECURITY.md §7, owner decision O-ACL approved 2026-11-30).
    /// Protected DACL, no inheritance from %ProgramData% (where every local user may read):
    ///   SYSTEM: Full control · Administrators: Full control ·
    ///   local group "ParvNegar Users" (when an administrator created it): Modify, the minimum ParvNegar needs
    ///     (read, write, create, rename and delete files; no permission or ownership change) ·
    ///   the Windows account that created the folder: Full control, only when it is a standard (not elevated)
    ///   account; this bootstrap owner is accepted only while it is the account running ParvNegar ·
    ///   named entries: accepted only on an administrator-owned root (owner SYSTEM or Administrators), and only
    ///   without permission-change, ownership or generic-all rights.
    /// Other standard Windows accounts get no access. Production model: an administrator (installer in Phase 7,
    /// or tools/admin/Repair-DataFolderAcl.ps1) owns the root; members of "ParvNegar Users" get Modify only.
    /// An unapproved owner or allow entry (root or any subfolder) makes the root insecure: ParvNegar stops and
    /// never removes the entry itself, because it cannot tell a mistake from an administrator's intent. Group membership is an OS-level prerequisite only: it
    /// never replaces ParvNegar sign-in, and the LMK stays protected by password + DPAPI LocalMachine device secret.
    /// The group is identified by its SID after one name lookup on the local machine; the application never
    /// creates the group and never changes group membership (tools/admin/Repair-DataFolderAcl.ps1 does, elevated).
    /// A new data root gets this DACL when ParvNegar creates it. An existing root is inspected at every start:
    ///   - a reparse point (junction or symbolic link) is refused, never followed or repaired;
    ///   - inheritance, a broad entry or a missing group entry is corrected only when the current account may
    ///     change the DACL, and only while holding the installation-wide data-root lock (no other ParvNegar
    ///     process is using the folder); the change only removes broad access or adds the approved group;
    ///   - otherwise the application stops with a Persian message and the folder is left unchanged.
    /// ParvNegar never adds Everyone or all local Users to make a permission error go away.
    /// Normal runtime never requires administrator rights.
    /// </summary>
    public static class DataFolderAcl
    {
        public const string UsersGroupName = "ParvNegar Users";

        /// <summary>Rights of the "ParvNegar Users" group: Modify (no ChangePermissions, no TakeOwnership).</summary>
        public const FileSystemRights GroupRights = FileSystemRights.Modify | FileSystemRights.Synchronize;

        // What ParvNegar needs on the root and (inherited) on its files: read, write, append, delete. Modify grants all of it.
        private const FileSystemRights Required = FileSystemRights.ReadData | FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete;

        private static readonly WellKnownSidType[] BroadSids =
        {
            WellKnownSidType.WorldSid, WellKnownSidType.BuiltinUsersSid, WellKnownSidType.AuthenticatedUserSid,
            WellKnownSidType.InteractiveSid, WellKnownSidType.BuiltinGuestsSid, WellKnownSidType.AnonymousSid,
        };

        /// <summary>SID of the local "ParvNegar Users" group, or null when no administrator has created it on this PC.</summary>
        public static SecurityIdentifier ResolveUsersGroup()
        {
            try
            {
                var sid = (SecurityIdentifier)new NTAccount(Environment.MachineName, UsersGroupName).Translate(typeof(SecurityIdentifier));
                // Only a local group of this machine (S-1-5-21-<machine>-RID), never a well-known or broad SID.
                return sid.AccountDomainSid != null && !BroadSids.Any(t => sid.IsWellKnown(t)) ? sid : null;
            }
            catch (Exception ex) when (ex is IdentityNotMappedException || ex is SystemException) { return null; }
        }

        /// <summary>Creates the root with the protected DACL, or validates (and narrows) an existing root.</summary>
        public static AclOutcome Prepare(string root, out AclReport report) => Prepare(root, ResolveUsersGroup(), out report);

        /// <summary>Prepare with an explicit group SID (null: no group on this PC). Tests use synthetic SIDs.</summary>
        public static AclOutcome Prepare(string root, SecurityIdentifier usersGroup, out AclReport report)
        {
            if (!Directory.Exists(root))
            {
                if (EnsureCreated(root, usersGroup, out var detail)) { report = Inspect(root, usersGroup); return report.IsSecure ? AclOutcome.Created : AclOutcome.Insecure; }
                report = Inspect(root, usersGroup);
                if (report.IsSecure) return AclOutcome.Secure;
                report.Error = report.Error ?? detail;
                return AclOutcome.Insecure;
            }
            report = Inspect(root, usersGroup);
            if (report.IsReparsePoint) return AclOutcome.Unsafe;
            if (report.IsSecure) return AclOutcome.Secure;
            if (report.Error == nameof(UnauthorizedAccessException)) return AclOutcome.Inaccessible;
            if (report.Error != null) return AclOutcome.Insecure;
            // An unapproved owner or named entry needs an administrator decision: leave the folder unchanged.
            if (report.UnapprovedOwner || report.UnapprovedAccess.Count > 0) return AclOutcome.Insecure;
            if (!report.CurrentUserHasAccess && report.BroadAccess.Count == 0 && !report.InheritsFromParent) return AclOutcome.Inaccessible;
            // Narrowing is maintenance on a shared folder: only while no other ParvNegar process uses it.
            DataRootGuard guard;
            try { guard = DataRootGuard.Acquire(root); }
            catch (DataRootInUseException) { return AclOutcome.InUse; }
            catch (DataRootUnavailableException) { return AclOutcome.Insecure; }
            using (guard)
            {
                if (!Narrow(root, usersGroup)) return AclOutcome.Insecure;
            }
            report = Inspect(root, usersGroup);
            return report.IsSecure ? AclOutcome.Repaired : AclOutcome.Insecure;
        }

        public static bool EnsureCreated(string root, out string detail) => EnsureCreated(root, ResolveUsersGroup(), out detail);

        public static bool EnsureCreated(string root, SecurityIdentifier usersGroup, out string detail)
        {
            if (Directory.Exists(root)) { detail = "existing folder: validated by Prepare"; return false; }
            Directory.CreateDirectory(root);
            try
            {
                new DirectoryInfo(root).SetAccessControl(PolicySecurity(null, usersGroup));
                detail = "protected ACL applied";
                return true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is PrivilegeNotHeldException || ex is InvalidOperationException)
            {
                detail = "ACL could not be applied: " + ex.GetType().Name;
                return false;
            }
        }

        public static AclReport Inspect(string root) => Inspect(root, ResolveUsersGroup());

        public static AclReport Inspect(string root, SecurityIdentifier usersGroup)
        {
            var r = new AclReport { Exists = Directory.Exists(root) };
            if (!r.Exists) return r;
            try
            {
                var info = new DirectoryInfo(root);
                r.IsReparsePoint = (info.Attributes & FileAttributes.ReparsePoint) != 0;
                if (r.IsReparsePoint) return r;
                var sec = info.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
                var rules = sec.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
                r.InheritsFromParent = !sec.AreAccessRulesProtected;
                var owner = sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
                r.OwnerSid = owner?.Value;
                var broad = BroadSids.Select(t => new SecurityIdentifier(t, null)).ToList();
                foreach (var rule in rules.Where(x => x.AccessControlType == AccessControlType.Allow))
                {
                    var sid = (SecurityIdentifier)rule.IdentityReference;
                    if (broad.Contains(sid) && !r.BroadAccess.Contains(sid.Value)) r.BroadAccess.Add(sid.Value);
                }
                if (usersGroup != null)
                {
                    var groupAllow = rules.Where(x => x.AccessControlType == AccessControlType.Allow && usersGroup.Equals(x.IdentityReference)
                                                  && (x.PropagationFlags & PropagationFlags.InheritOnly) == 0)
                                          .Aggregate((FileSystemRights)0, (a, x) => a | x.FileSystemRights);
                    r.UsersGroupMissing = (groupAllow & FileSystemRights.Modify) != FileSystemRights.Modify;
                }
                using (var me = WindowsIdentity.GetCurrent())
                {
                    var mine = new HashSet<SecurityIdentifier> { me.User };
                    if (me.Groups != null) foreach (var g in me.Groups.OfType<SecurityIdentifier>()) mine.Add(g);
                    FileSystemRights allow = 0, deny = 0;
                    foreach (var rule in rules)
                    {
                        if (!mine.Contains((SecurityIdentifier)rule.IdentityReference)) continue;
                        if ((rule.PropagationFlags & PropagationFlags.InheritOnly) != 0) continue;
                        if (rule.AccessControlType == AccessControlType.Allow) allow |= rule.FileSystemRights; else deny |= rule.FileSystemRights;
                    }
                    r.CurrentUserHasAccess = (allow & Required) == Required && (deny & Required) == 0;
                    r.UnapprovedOwner = !IsApprovedOwner(owner, me.User);
                    // Inherited entries are covered by InheritsFromParent and removed by narrowing.
                    foreach (var u in UnapprovedEntries(rules.Where(x => !x.IsInherited), owner, usersGroup)) r.UnapprovedAccess.Add(".|" + u);
                    ScanSubfolders(info, info.FullName.Length, owner, usersGroup, r);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is InvalidOperationException || ex is PrivilegeNotHeldException)
            {
                r.Error = ex.GetType().Name;
            }
            return r;
        }

        // Rights that let a non-administrator change who has access: WRITE_DAC, WRITE_OWNER, GENERIC_ALL.
        private const FileSystemRights Excessive = FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | (FileSystemRights)0x10000000;
        private static readonly SecurityIdentifier SystemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        private static readonly SecurityIdentifier AdminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

        /// <summary>SYSTEM or Administrators own the root (production model), or the account running ParvNegar does (bootstrap).</summary>
        internal static bool IsApprovedOwner(SecurityIdentifier owner, SecurityIdentifier currentUser)
            => owner != null && (owner.Equals(SystemSid) || owner.Equals(AdminsSid) || owner.Equals(currentUser));

        /// <summary>
        /// Allow entries outside the policy, as "sid|rights". Broad SIDs are reported separately (BroadAccess).
        /// Approved: SYSTEM and Administrators; the "ParvNegar Users" group and CREATOR OWNER without excessive
        /// rights; the bootstrap owner on a root it owns; on an administrator-owned root, named entries without
        /// excessive rights (only an administrator can have added them).
        /// </summary>
        internal static List<string> UnapprovedEntries(IEnumerable<FileSystemAccessRule> rules, SecurityIdentifier owner, SecurityIdentifier usersGroup)
        {
            var list = new List<string>();
            var broad = BroadSids.Select(t => new SecurityIdentifier(t, null)).ToList();
            bool adminOwned = owner != null && (owner.Equals(SystemSid) || owner.Equals(AdminsSid));
            foreach (var rule in rules.Where(x => x.AccessControlType == AccessControlType.Allow))
            {
                var sid = (SecurityIdentifier)rule.IdentityReference;
                if (broad.Contains(sid) || sid.Equals(SystemSid) || sid.Equals(AdminsSid)) continue;
                bool excessive = (rule.FileSystemRights & Excessive) != 0;
                bool ok;
                if (usersGroup != null && sid.Equals(usersGroup)) ok = !excessive;
                else if (sid.IsWellKnown(WellKnownSidType.CreatorOwnerSid)) ok = !excessive;
                else if (!adminOwned && owner != null && sid.Equals(owner)) ok = true;
                else ok = adminOwned && !excessive;
                if (!ok) list.Add(sid.Value + "|" + ((int)rule.FileSystemRights).ToString("X", System.Globalization.CultureInfo.InvariantCulture));
            }
            return list;
        }

        /// <summary>
        /// Subfolders: explicit allow entries must pass the same rules, broad explicit entries are refused, and a
        /// junction or symbolic link inside the root is refused (never followed). Files are not scanned.
        /// </summary>
        private static void ScanSubfolders(DirectoryInfo dir, int rootLength, SecurityIdentifier rootOwner, SecurityIdentifier usersGroup, AclReport r)
        {
            var broad = BroadSids.Select(t => new SecurityIdentifier(t, null)).ToList();
            foreach (var sub in dir.GetDirectories())
            {
                var rel = "." + sub.FullName.Substring(rootLength);
                if ((sub.Attributes & FileAttributes.ReparsePoint) != 0) { r.UnapprovedAccess.Add(rel + "|link"); continue; }
                var explicitRules = sub.GetAccessControl(AccessControlSections.Access).GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
                foreach (var b in explicitRules.Where(x => x.AccessControlType == AccessControlType.Allow && broad.Contains((SecurityIdentifier)x.IdentityReference)))
                    r.UnapprovedAccess.Add(rel + "|" + b.IdentityReference.Value + "|broad");
                foreach (var u in UnapprovedEntries(explicitRules, rootOwner, usersGroup)) r.UnapprovedAccess.Add(rel + "|" + u);
                ScanSubfolders(sub, rootLength, rootOwner, usersGroup, r);
            }
        }

        /// <summary>True when this process runs with the Administrators group enabled (elevated, or UAC off).</summary>
        private static bool IsElevatedAdministrator(WindowsIdentity me) => new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator);

        public static bool Narrow(string root) => Narrow(root, ResolveUsersGroup());

        /// <summary>
        /// Narrows an existing root to the policy: protected DACL, broad entries removed, explicit named entries
        /// kept, SYSTEM / Administrators / current account / "ParvNegar Users" added. Never follows a reparse
        /// point. Data is never moved or deleted; on failure the folder is left as it was. The caller holds the
        /// data-root lock (Prepare does).
        /// </summary>
        public static bool Narrow(string root, SecurityIdentifier usersGroup)
        {
            try
            {
                var info = new DirectoryInfo(root);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                var current = info.GetAccessControl(AccessControlSections.Access);
                var broad = BroadSids.Select(t => new SecurityIdentifier(t, null)).ToList();
                var keep = current.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                    .Where(x => !broad.Contains((SecurityIdentifier)x.IdentityReference)).ToList();
                info.SetAccessControl(PolicySecurity(keep, usersGroup));
                return true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is PrivilegeNotHeldException || ex is InvalidOperationException)
            {
                return false;
            }
        }

        private static DirectorySecurity PolicySecurity(IEnumerable<FileSystemAccessRule> explicitRules, SecurityIdentifier usersGroup)
        {
            var sec = new DirectorySecurity();
            sec.SetAccessRuleProtection(true, false);
            var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            // A standard account that creates the root owns it (bootstrap) and needs an explicit entry. An elevated
            // administrator is covered by the Administrators entry, and the root is then administrator-owned.
            using (var me = WindowsIdentity.GetCurrent())
                if (!IsElevatedAdministrator(me))
                    sec.AddAccessRule(new FileSystemAccessRule(me.User, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            if (explicitRules != null)
                foreach (var r in explicitRules) sec.AddAccessRule(r); // named allow and deny entries set by an administrator
            if (usersGroup != null)
                sec.AddAccessRule(new FileSystemAccessRule(usersGroup, GroupRights, inherit, PropagationFlags.None, AccessControlType.Allow));
            return sec;
        }
    }
}
