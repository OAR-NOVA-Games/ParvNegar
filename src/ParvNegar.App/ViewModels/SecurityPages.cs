using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using ParvNegar.App.Services;
using ParvNegar.Application.Security;
using ParvNegar.Domain;

namespace ParvNegar.App.ViewModels
{
    public sealed class RecipientItem
    {
        public Guid Id { get; set; }
        public string Label { get; set; }
    }

    /// <summary>
    /// LMK rotation and ownership transfer wizard (PHASE-03A-DESIGN §11, §18). Work runs on a background task; the
    /// page shows real steps only. Secrets come from PasswordBoxes through code-behind and are never stored here.
    /// Success is shown only after the commit has been verified (the session then ends).
    /// </summary>
    public sealed class RotationPageViewModel : PageViewModel
    {
        public enum WizardStep { Intro, Working, Confirm, Committing }

        private WizardStep _step = WizardStep.Intro;
        private string _progress;
        private string _code;
        private bool _useNewAccount;
        private RecipientItem _recipient;

        public RotationPageViewModel(Shell shell, bool transfer) : base(shell)
        {
            IsTransfer = transfer;
            CancelCommand = new RelayCommand(Cancel);
            if (transfer)
                try
                {
                    foreach (var a in Sm.ListAccounts(Sm.Token).Where(a => a.Role == AccountRole.Delegate && a.Status == AccountStatus.Active && a.HasPassword))
                        Recipients.Add(new RecipientItem { Id = a.Id, Label = a.DisplayName + " (" + a.Username + ")" });
                }
                catch (Exception ex) when (ex is UnauthorizedOperationException || ex is SessionExpiredException) { Error(Strings.NotAllowed); }
            _useNewAccount = Recipients.Count == 0;
        }

        public override string Title => IsTransfer ? Strings.TransferTitle : Strings.RotationTitle;
        public bool IsTransfer { get; }
        public bool IsRotation => !IsTransfer;
        public ObservableCollection<RecipientItem> Recipients { get; } = new ObservableCollection<RecipientItem>();
        public RecipientItem SelectedRecipient { get => _recipient; set => SetProperty(ref _recipient, value); }
        public bool UseNewAccount { get => _useNewAccount; set { SetProperty(ref _useNewAccount, value); OnPropertyChanged(nameof(UseExisting)); } }
        public bool UseExisting { get => !_useNewAccount; set => UseNewAccount = !value; }
        public string NewUsername { get; set; }
        public string NewDisplayName { get; set; }
        public WizardStep Step { get => _step; private set { SetProperty(ref _step, value); OnPropertyChanged(nameof(IsIntro)); OnPropertyChanged(nameof(IsWorking)); OnPropertyChanged(nameof(IsConfirm)); } }
        public bool IsIntro => _step == WizardStep.Intro;
        public bool IsWorking => _step == WizardStep.Working || _step == WizardStep.Committing;
        public bool IsConfirm => _step == WizardStep.Confirm;
        public string ProgressText { get => _progress; private set => SetProperty(ref _progress, value); }
        public string DisplayCode => _code == null ? null : _redact ? RecoveryKeyPageViewModel.EvidenceSample : RecoveryKeyPageViewModel.FormatCode(_code);
        public ICommand CancelCommand { get; }

        /// <summary>The synthetic key for the evidence flow's own confirmation (SmokeFlow only; never bound to the UI).</summary>
        internal string ShownCode => _code;

        private bool _redact;
        /// <summary>Screenshot evidence only (SmokeFlow): a labelled, non-functional sample instead of the synthetic key.</summary>
        internal bool RedactForEvidence { get => _redact; set { _redact = value; OnPropertyChanged(nameof(DisplayCode)); } }

        /// <summary>Re-authentication, then preparation on a worker thread.</summary>
        public void Start(string ownerPassword, string recipientCurrent, string recipientNew, string recipientRepeat)
        {
            if (IsTransfer && !string.Equals(recipientNew, recipientRepeat, StringComparison.Ordinal)) { Error(Strings.PasswordsDiffer); return; }
            if (IsTransfer && !UseNewAccount && SelectedRecipient == null) { Error(Strings.For(RotationResult.InvalidRecipient)); return; }
            SessionToken token;
            SecurityTicket ticket;
            try
            {
                token = Sm.Token;
                var a = Sm.Reauthenticate(token, ownerPassword, IsTransfer ? SecurityIntent.Transfer : SecurityIntent.Rotation, out ticket);
                if (!Report(a)) return;
            }
            catch (SessionExpiredException) { return; }
            var recipient = IsTransfer ? new TransferRecipient
            {
                ExistingAccountId = UseNewAccount ? (Guid?)null : SelectedRecipient.Id, NewUsername = UseNewAccount ? NewUsername : null,
                NewDisplayName = UseNewAccount ? NewDisplayName : null, CurrentPassword = UseNewAccount ? null : recipientCurrent, NewPassword = recipientNew,
            } : null;
            Message = null;
            Step = WizardStep.Working;
            ProgressText = StageText(RotationStage.Preparing);
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var progress = new Progress<RotationStage>(st => ProgressText = StageText(st));
            Task.Run(() =>
            {
                try { return IsTransfer ? Sm.BeginTransfer(token, ticket, recipient, progress) : Sm.BeginRotation(token, ticket, progress); }
                catch (SessionExpiredException) { return null; }
            }).ContinueWith(t => ui.BeginInvoke(new Action(() =>
            {
                if (Shell.Page != this) return; // locked or navigated away meanwhile
                var r = t.Result;
                if (r == null) return;
                if (!r.Ok) { Step = WizardStep.Intro; Error(r.Result == RotationResult.PasswordPolicy ? Strings.For(r.PasswordProblem) : Strings.For(r.Result)); return; }
                _code = r.RecoveryKeyCode;
                OnPropertyChanged(nameof(DisplayCode));
                Step = WizardStep.Confirm;
            })));
        }

        public void Confirm(string lastGroup)
        {
            Step = WizardStep.Committing;
            ProgressText = StageText(RotationStage.Committing);
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            Task.Run(() => Sm.ConfirmOperationRecoveryKey(lastGroup)).ContinueWith(t => ui.BeginInvoke(new Action(() =>
            {
                var r = t.Result;
                if (r.Result == RotationResult.WrongCode) { if (Shell.Page == this) { Step = WizardStep.Confirm; Error(Strings.RecoveryKeyConfirmWrong); } return; }
                _code = null;
                var done = r.Ok ? (IsTransfer ? Strings.TransferDone : Strings.RotationDone) : Strings.For(r.Result);
                Shell.NavigateForState();
                if (r.Ok) Shell.Page?.Inform(done); else Shell.Page?.Warn(done);
            })));
        }

        private void Cancel()
        {
            if (_step == WizardStep.Intro) { Shell.NavigateForState(); return; }
            var r = Sm.CancelOperation();
            _code = null;
            Shell.NavigateForState();
            Shell.Page?.Inform(Strings.For(r.Result) ?? Strings.RotationCancelled);
        }

        private static string StageText(RotationStage s)
        {
            switch (s)
            {
                case RotationStage.Preparing: return "۱ از ۶: آماده‌سازی و بررسی پیش‌نیازها";
                case RotationStage.CopyingDatabase: return "۲ از ۶: تهیه نسخه سازگار از پایگاه داده";
                case RotationStage.Rekeying: return "۳ از ۶: رمزگذاری دوباره با کلید تازه";
                case RotationStage.Verifying: return "۴ از ۶: بررسی درستی و یکسان بودن اطلاعات";
                case RotationStage.WritingEnvelopes: return "۵ از ۶: ساخت کلیدهای دسترسی تازه";
                case RotationStage.Committing: return "۶ از ۶: ثبت نهایی و بررسی نسل تازه";
                default: return Strings.RotationProgress;
            }
        }

        public override void Clear() { _code = null; OnPropertyChanged(nameof(DisplayCode)); base.Clear(); }
    }

    /// <summary>Post-commit restricted state: fresh-backup offer and retirement of the previous generation (§18.9).</summary>
    public sealed class MaintenancePageViewModel : PageViewModel
    {
        private MaintenanceStatus _status;

        public MaintenancePageViewModel(Shell shell) : base(shell)
        {
            DeclineCommand = new RelayCommand(Decline);
            RetryCommand = new RelayCommand(Retry);
            SignOutCommand = new RelayCommand(() => Sm.Lock(LockReason.Logout));
            Load();
        }

        public override string Title => Strings.MaintenanceTitle;
        public bool IsBackupOffer => _status?.Step == MaintenanceStep.BackupOffer;
        public bool IsRetirementBlocked => _status?.Step == MaintenanceStep.RetirementBlocked || _status?.Step == MaintenanceStep.Retirement;
        public string GenerationText => _status == null ? null : PersianText.ToPersianDigits(_status.GenerationNumber.ToString(CultureInfo.InvariantCulture));
        public ICommand DeclineCommand { get; }
        public ICommand RetryCommand { get; }
        public ICommand SignOutCommand { get; }

        internal void Load()
        {
            _status = Sm.GetMaintenanceStatus();
            OnPropertyChanged(nameof(IsBackupOffer)); OnPropertyChanged(nameof(IsRetirementBlocked)); OnPropertyChanged(nameof(GenerationText));
            if (_status.Step == MaintenanceStep.RetirementBlocked) Error(Strings.RetirementBlocked);
            else if (_status.BackupFailed) Error(Strings.BackupFailed);
        }

        public void CreateBackup(string passphrase, string repeat)
        {
            if (!string.Equals(passphrase, repeat, StringComparison.Ordinal)) { Error(Strings.PasswordsDiffer); return; }
            var path = Shell.Dialogs.SaveFile(Strings.BackupFileFilter, "ParvNegar-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".pnbk");
            if (path == null) return;
            SessionToken token;
            try { token = Sm.Token; } catch (SessionExpiredException) { return; }
            IsBusy = true;
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            Task.Run(() =>
            {
                try { return (SessionManager.BackupOfferResult?)Sm.CreateFreshBackup(token, path, passphrase); }
                catch (Exception ex) when (ex is SessionExpiredException || ex is UnauthorizedOperationException) { return null; }
            }).ContinueWith(t => ui.BeginInvoke(new Action(() =>
            {
                IsBusy = false;
                if (Shell.Page != this || t.Result == null) return;
                switch (t.Result.Value)
                {
                    case SessionManager.BackupOfferResult.Created: Shell.NavigateForState(); Shell.Page?.Inform(Strings.BackupCreated); break;
                    case SessionManager.BackupOfferResult.PasswordPolicy: Error(Strings.BackupPassphrase); break;
                    default: Load(); Error(Strings.BackupFailed); break;
                }
            })));
        }

        private void Decline()
        {
            try { if (Sm.DeclineFreshBackup(Sm.Token)) { Shell.NavigateForState(); if (Shell.Page is MaintenancePageViewModel m) m.Load(); } else Error(Strings.For(RotationResult.WrongState)); }
            catch (Exception ex) when (ex is SessionExpiredException || ex is UnauthorizedOperationException) { }
        }

        private void Retry()
        {
            try { if (Sm.RetryRetirement(Sm.Token)) Shell.NavigateForState(); else Load(); }
            catch (Exception ex) when (ex is SessionExpiredException || ex is UnauthorizedOperationException) { }
        }
    }

    /// <summary>Owner-only restricted state: only a license import (or signing out) is possible (§18.8).</summary>
    public sealed class LicenseRepairPageViewModel : PageViewModel
    {
        public LicenseRepairPageViewModel(Shell shell) : base(shell)
        {
            ImportCommand = new RelayCommand(Import);
            SignOutCommand = new RelayCommand(() => Sm.Lock(LockReason.Logout));
        }

        public override string Title => Strings.LicenseRepairTitle;
        public string Status => Sm.License != null && Sm.License.Status == ParvNegar.Licensing.LicenseStatus.Superseded ? Strings.LicenseRepairFloorNewer : Strings.For(Sm.License);
        public ICommand ImportCommand { get; }
        public ICommand SignOutCommand { get; }

        public void ImportBytes(byte[] bytes)
        {
            var r = Sm.ImportLicense(bytes);
            OnPropertyChanged(nameof(Status));
            if (r.IsValid) { Shell.NavigateForState(); Shell.Page?.Inform(Strings.LicenseValid); }
            else Error(Strings.For(r));
        }

        private void Import()
        {
            var path = Shell.Dialogs.OpenFile(Strings.LicenseFileFilter);
            if (path == null) return;
            try { ImportBytes(FileLimits.ReadSmall(path)); }
            catch (System.IO.InvalidDataException) { Error(Strings.FileTooLarge); }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) { Error(Strings.FileUnreadable); }
        }
    }

    /// <summary>
    /// Restricted Persian flow for the ambiguous interrupted operation (ADR-P3A-05). Step 1 verifies both recovery keys
    /// and the successor; nothing is written. Step 2 shows only non-sensitive facts and needs an explicit confirmation and
    /// the successor's new password. No business data of either generation is ever shown.
    /// </summary>
    public sealed class InterruptedOperationPageViewModel : PageViewModel
    {
        private string _successor = "";
        private InterruptedGenerationSummary _summary;
        private bool _acknowledged;

        public InterruptedOperationPageViewModel(Shell shell, string notice) : base(shell)
        {
            BackCommand = new RelayCommand(() => { Sm.CancelInterruptedGeneration(); Shell.NavigateForState(); });
            CancelCommand = new RelayCommand(() => { Sm.CancelInterruptedGeneration(); Summary = null; Message = null; });
            if (notice != null) Warn(notice);
        }

        public override string Title => Strings.InterruptedTitle;
        public string Successor { get => _successor; set => SetProperty(ref _successor, value); }
        public bool Acknowledged { get => _acknowledged; set => SetProperty(ref _acknowledged, value); }
        public InterruptedGenerationSummary Summary
        {
            get => _summary;
            private set
            {
                SetProperty(ref _summary, value);
                OnPropertyChanged(nameof(IsVerifying)); OnPropertyChanged(nameof(IsConfirming));
                OnPropertyChanged(nameof(KindText)); OnPropertyChanged(nameof(GenerationsText)); OnPropertyChanged(nameof(SuccessorText));
            }
        }
        public bool IsVerifying => _summary == null;
        public bool IsConfirming => _summary != null;
        public string KindText => _summary == null ? null : Strings.InterruptedKind(_summary.OperationKind);
        public string GenerationsText => _summary == null ? null : Strings.InterruptedGenerations(_summary.SourceGenerationNumber, _summary.TargetGenerationNumber);
        public string SuccessorText => _summary?.SuccessorUsername;
        public ICommand BackCommand { get; }
        public ICommand CancelCommand { get; }

        /// <summary>Step 1. The key texts come straight from the input boxes and are not kept by the page.</summary>
        public void Verify(string sourceKey, string targetKey)
        {
            var r = Sm.ValidateInterruptedGeneration(sourceKey, Successor, targetKey);
            if (!r.Ok) { Error(Strings.For(r)); return; }
            Summary = r.Summary;
            Inform(Strings.InterruptedVerified);
        }

        /// <summary>Step 2: explicit confirmation, new password for the successor, then the standard recovery key presentation.</summary>
        public void Complete(string password, string repeat)
        {
            if (!Acknowledged) { Error(Strings.InterruptedConfirmRequired); return; }
            if (!string.Equals(password, repeat, StringComparison.Ordinal)) { Error(Strings.PasswordsDiffer); return; }
            var r = Sm.CompleteInterruptedGeneration(password);
            if (r.Ok) { Shell.ShowRecoveryKey(r.RecoveryKeyCode, replacesKey: true); return; }
            if (r.Result == InterruptedGenerationResult.CommittedRecoveryPending)
            {
                Shell.Show(new RecoveryPageViewModel(Shell, deviceLost: Sm.State == AppState.RecoveryRequired));
                Shell.Page?.Warn(Strings.InterruptedCommittedPending);
                return;
            }
            if (r.Result != InterruptedGenerationResult.PasswordPolicy) Summary = null;
            Error(Strings.For(r));
        }

        public override void Clear()
        {
            Sm.CancelInterruptedGeneration();
            _summary = null;
            base.Clear();
        }
    }
}
