using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParvNegar.Application.School;
using ParvNegar.Application.Security;
using ParvNegar.Domain;

namespace ParvNegar.App.ViewModels
{
    /// <summary>
    /// Shared helpers of the school pages. Every call goes through <see cref="SchoolService"/>, which authorizes in the
    /// service layer; hidden buttons are convenience only. Results are mapped to Persian messages, never to exception text.
    /// </summary>
    public abstract class SchoolPageBase : PageViewModel
    {
        protected SchoolPageBase(Shell shell) : base(shell) { }

        protected SchoolService Svc => Shell.School;
        protected SessionToken T => Sm.Token;
        protected bool Can(string permission) => Sm.HasSession && Sm.IsAuthorized(Sm.Token, permission);

        /// <summary>Runs a write; shows the localized result. Returns the new or changed id on success.</summary>
        protected Guid? Do(Func<SchoolResult> write, string success = null)
        {
            try
            {
                var r = write();
                if (r.Ok) { Success(success ?? Strings.Saved); return r.Id; }
                Error(Strings.School(r.Error));
                OnFailed(r);
                return null;
            }
            catch (Exception ex) when (ex is UnauthorizedOperationException || ex is SessionExpiredException) { Error(Strings.NotAllowed); return null; }
        }

        protected virtual void OnFailed(SchoolResult r) { }

        protected TResult Load<TResult>(Func<TResult> read, TResult fallback)
        {
            try { return read(); }
            catch (Exception ex) when (ex is UnauthorizedOperationException || ex is SessionExpiredException) { Error(Strings.NotAllowed); return fallback; }
        }

        protected static void Fill<TItem>(ObservableCollection<TItem> target, IEnumerable<TItem> items)
        {
            target.Clear();
            foreach (var i in items) target.Add(i);
        }

        public static IReadOnlyList<int> GradeChoices { get; } = new[] { 1, 2, 3, 4, 5, 6 };

        /// <summary>Solar Hijri date text (1405/07/01, Persian or Latin digits) to a Gregorian date; null when invalid.</summary>
        public static DateTime? ParseSolar(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var digits = new string(text.Trim().Select(ch => { int d = NationalId.DigitValue(ch); return d >= 0 ? (char)('0' + d) : ch; }).ToArray());
            var parts = digits.Split('/', '-', '.');
            if (parts.Length != 3 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var y)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
                || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var d2)) return null;
            try { return new PersianCalendar().ToDateTime(y, m, d2, 0, 0, 0, 0); }
            catch (ArgumentOutOfRangeException) { return null; }
        }

        public static string FormatSolar(DateTime d)
        {
            var pc = new PersianCalendar();
            return string.Format(CultureInfo.InvariantCulture, "{0:0000}/{1:00}/{2:00}", pc.GetYear(d), pc.GetMonth(d), pc.GetDayOfMonth(d));
        }
    }

    /// <summary>A two-click confirmation for destructive or irreversible actions (no modal dialogs).</summary>
    public sealed class ArmedAction
    {
        private object _armedFor;
        public bool Confirm(object target) { if (Equals(_armedFor, target)) { _armedFor = null; return true; } _armedFor = target; return false; }
        public void Reset() => _armedFor = null;
    }

    public sealed class Choice<TValue>
    {
        public Choice(TValue value, string name) { Value = value; Name = name; }
        public TValue Value { get; }
        public string Name { get; }
        public override string ToString() => Name;
    }

    // ---------------------------------------------------------------- years, teachers and classes

    public sealed class YearItem
    {
        public YearInfo Info { get; set; }
        public string Label => Info.Label;
        public string State => Strings.YearState(Info.State);
        public string Range => SchoolPageBase.FormatSolar(Info.StartDate) + " – " + SchoolPageBase.FormatSolar(Info.EndDate);
    }

    public sealed class ClassItem
    {
        public ClassInfo Info { get; set; }
        public string Text => Strings.GradeName(Info.Grade) + " · " + Info.Code + " · " + Info.Name + (string.IsNullOrEmpty(Info.TeacherName) ? "" : " · " + Info.TeacherName);
        public override string ToString() => Text;
    }

    public sealed class SchoolYearsViewModel : SchoolPageBase
    {
        private YearItem _selectedYear;
        private TeacherInfo _selectedTeacher, _newClassTeacher;
        private ClassItem _selectedClass;
        private string _newYear = "", _newTeacher = "", _newClassCode = "", _newClassName = "", _correctionReason = "";
        private int _newClassGrade = 1;
        private readonly ArmedAction _close = new ArmedAction();

        public SchoolYearsViewModel(Shell shell) : base(shell)
        {
            CanManage = Can(Permissions.YearManage);
            IsOwner = Can(Permissions.YearCorrection);
            CreateYearCommand = new RelayCommand(CreateYear, () => CanManage);
            ActivateCommand = new RelayCommand(() => { if (SelectedYear != null && Do(() => Svc.ActivateYear(T, SelectedYear.Info.Id)) != null) Reload(); }, () => CanManage);
            CloseCommand = new RelayCommand(CloseYear, () => CanManage);
            AddTeacherCommand = new RelayCommand(() => { if (Do(() => Svc.AddTeacher(T, NewTeacher)) != null) { NewTeacher = ""; LoadTeachers(); } }, () => CanManage);
            RetireTeacherCommand = new RelayCommand(() => { if (SelectedTeacher != null && Do(() => Svc.RetireTeacher(T, SelectedTeacher.Id)) != null) LoadTeachers(); }, () => CanManage);
            CreateClassCommand = new RelayCommand(CreateClass, () => CanManage);
            SaveClassCommand = new RelayCommand(SaveClass, () => CanManage);
            EndCorrectionCommand = new RelayCommand(() => { Sm.EndYearCorrection(T); RefreshCorrection(); });
            Reload();
        }

        public override string Title => Strings.YearsTitle;
        public bool CanManage { get; }
        public bool IsOwner { get; }
        public ObservableCollection<YearItem> Years { get; } = new ObservableCollection<YearItem>();
        public ObservableCollection<TeacherInfo> Teachers { get; } = new ObservableCollection<TeacherInfo>();
        public ObservableCollection<TeacherInfo> TeacherChoices { get; } = new ObservableCollection<TeacherInfo>();
        public ObservableCollection<ClassItem> Classes { get; } = new ObservableCollection<ClassItem>();
        public IReadOnlyList<int> Grades => GradeChoices;

        public YearItem SelectedYear { get => _selectedYear; set { if (SetProperty(ref _selectedYear, value)) { _close.Reset(); LoadClasses(); RefreshCorrection(); } } }
        public TeacherInfo SelectedTeacher { get => _selectedTeacher; set => SetProperty(ref _selectedTeacher, value); }
        public ClassItem SelectedClass
        {
            get => _selectedClass;
            set
            {
                if (!SetProperty(ref _selectedClass, value) || value == null) return;
                NewClassGrade = value.Info.Grade; NewClassCode = value.Info.Code; NewClassName = value.Info.Name;
                NewClassTeacher = TeacherChoices.FirstOrDefault(t => t.Id == value.Info.TeacherId) ?? TeacherChoices.FirstOrDefault();
            }
        }
        public string NewYear { get => _newYear; set => SetProperty(ref _newYear, value); }
        public string NewTeacher { get => _newTeacher; set => SetProperty(ref _newTeacher, value); }
        public int NewClassGrade { get => _newClassGrade; set => SetProperty(ref _newClassGrade, value); }
        public string NewClassCode { get => _newClassCode; set => SetProperty(ref _newClassCode, value); }
        public string NewClassName { get => _newClassName; set => SetProperty(ref _newClassName, value); }
        public TeacherInfo NewClassTeacher { get => _newClassTeacher; set => SetProperty(ref _newClassTeacher, value); }
        public string CorrectionReason { get => _correctionReason; set => SetProperty(ref _correctionReason, value); }
        public bool SelectedIsClosed => SelectedYear?.Info.State == AcademicYearState.Closed;
        public bool CanCorrect => IsOwner && SelectedIsClosed;
        public string CorrectionStatus
        {
            get
            {
                var y = Sm.HasSession ? Sm.ActiveCorrectionYear(T) : null;
                if (y == null) return Strings.CorrectionNone;
                var left = Sm.CorrectionRemaining(T);
                return Strings.CorrectionActive + ((int)Math.Ceiling(left.TotalMinutes)).ToString(CultureInfo.InvariantCulture);
            }
        }

        public ICommand CreateYearCommand { get; }
        public ICommand ActivateCommand { get; }
        public ICommand CloseCommand { get; }
        public ICommand AddTeacherCommand { get; }
        public ICommand RetireTeacherCommand { get; }
        public ICommand CreateClassCommand { get; }
        public ICommand SaveClassCommand { get; }
        public ICommand EndCorrectionCommand { get; }

        private void Reload()
        {
            var keep = SelectedYear?.Info.Id;
            Fill(Years, Load(() => Svc.ListYears(T), new YearInfo[0]).Select(y => new YearItem { Info = y }));
            LoadTeachers();
            SelectedYear = Years.FirstOrDefault(y => y.Info.Id == keep) ?? Years.FirstOrDefault(y => y.Info.State == AcademicYearState.Active) ?? Years.FirstOrDefault();
            OnPropertyChanged(nameof(SelectedYear));
            LoadClasses();
            RefreshCorrection();
        }

        private void LoadTeachers()
        {
            var list = Load(() => Svc.ListTeachers(T), new TeacherInfo[0]);
            Fill(Teachers, list);
            Fill(TeacherChoices, new[] { new TeacherInfo { Id = Guid.Empty, Name = Strings.NoTeacher } }.Concat(list));
            NewClassTeacher = TeacherChoices.FirstOrDefault();
        }

        private void LoadClasses()
        {
            Classes.Clear();
            if (SelectedYear == null) return;
            Fill(Classes, Load(() => Svc.ListClasses(T, SelectedYear.Info.Id), new ClassInfo[0]).Select(k => new ClassItem { Info = k }));
        }

        private void RefreshCorrection()
        {
            OnPropertyChanged(nameof(SelectedIsClosed)); OnPropertyChanged(nameof(CanCorrect)); OnPropertyChanged(nameof(CorrectionStatus));
        }

        private void CreateYear()
        {
            var digits = new string((NewYear ?? "").Trim().Select(ch => { int d = NationalId.DigitValue(ch); return d >= 0 ? (char)('0' + d) : ch; }).ToArray());
            if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var y) || y < 1300 || y > 1500) { Error(Strings.School(SchoolErrors.InvalidInput)); return; }
            if (Do(() => Svc.CreateYear(T, y)) != null) { NewYear = ""; Reload(); }
        }

        private void CloseYear()
        {
            if (SelectedYear == null) { Error(Strings.SelectYearFirst); return; }
            if (!_close.Confirm(SelectedYear.Info.Id)) { Error(Strings.ConfirmCloseYear); return; }
            if (Do(() => Svc.CloseYear(T, SelectedYear.Info.Id)) != null) Reload();
        }

        private Guid? TeacherId => NewClassTeacher == null || NewClassTeacher.Id == Guid.Empty ? (Guid?)null : NewClassTeacher.Id;

        private void CreateClass()
        {
            if (SelectedYear == null) { Error(Strings.SelectYearFirst); return; }
            if (Do(() => Svc.CreateClass(T, SelectedYear.Info.Id, NewClassGrade, NewClassCode, NewClassName, TeacherId)) != null) { NewClassCode = ""; NewClassName = ""; LoadClasses(); }
        }

        private void SaveClass()
        {
            if (SelectedClass == null) { Error(Strings.School(SchoolErrors.ClassInput)); return; }
            if (Do(() => Svc.UpdateClass(T, SelectedClass.Info.Id, NewClassCode, NewClassName, TeacherId)) != null) LoadClasses();
        }

        /// <summary>Called by the view with the Owner's password (fresh re-authentication; never stored).</summary>
        public void BeginCorrection(string password)
        {
            if (SelectedYear == null) { Error(Strings.SelectYearFirst); return; }
            try
            {
                var auth = Sm.Reauthenticate(T, password, SecurityIntent.YearCorrection, out var ticket);
                if (!auth.Ok) { Error(Strings.For(auth)); return; }
                var r = Sm.BeginYearCorrection(T, ticket, SelectedYear.Info.Id, CorrectionReason);
                switch (r)
                {
                    case YearCorrectionResult.Success: CorrectionReason = ""; Success(Strings.CorrectionActive.TrimEnd(':', ' ')); break;
                    case YearCorrectionResult.ReasonRequired: Error(Strings.CorrectionReason); break;
                    case YearCorrectionResult.Unauthorized: Error(Strings.NotAllowed); break;
                    default: Error(Strings.School(SchoolErrors.InvalidTransition)); break;
                }
            }
            catch (Exception ex) when (ex is UnauthorizedOperationException || ex is SessionExpiredException) { Error(Strings.NotAllowed); }
            RefreshCorrection();
        }

        public override void Clear() { Years.Clear(); Teachers.Clear(); TeacherChoices.Clear(); Classes.Clear(); CorrectionReason = ""; base.Clear(); }
    }

    // ---------------------------------------------------------------- subjects, assessment periods and the priority catalog

    public sealed class SubjectItem
    {
        public SubjectOfferingInfo Info { get; set; }
        public string Text => Info.Name + (Info.Applicable ? "" : " (" + Strings.SubjectNotApplicable + ")") + (Info.Retired ? " · " + Strings.Retired : "");
    }

    public sealed class PeriodItem
    {
        public PeriodInfo Info { get; set; }
        public string Text => Info.Order.ToString(CultureInfo.InvariantCulture) + ". " + Info.Name + " · " + SchoolPageBase.FormatSolar(Info.Start) + " – " + SchoolPageBase.FormatSolar(Info.End);
    }

    public sealed class PriorityItem
    {
        public PriorityInfo Info { get; set; }
        public string Text => Info.Label + (Info.Retired ? " · " + Strings.Retired : "");
        public override string ToString() => Info.Label;
    }

    public sealed class TalentCategoryRow
    {
        public TalentCategoryInfo Info { get; set; }
        public string Text => Info.Label + (Info.Retired ? " · " + Strings.Retired : "");
    }

    public sealed class TalentOptionRow
    {
        public TalentOptionInfo Info { get; set; }
        public string Text => Info.Label + (Info.Retired ? " · " + Strings.Retired : "");
    }

    public sealed class CatalogsViewModel : SchoolPageBase
    {
        private YearItem _year;
        private int _grade = 1;
        private SubjectItem _subject;
        private PeriodItem _period;
        private PriorityItem _priority;
        private string _subjectName = "", _periodName = "", _periodStart = "", _periodEnd = "", _priorityLabel = "";
        private bool _applicable = true;

        public CatalogsViewModel(Shell shell) : base(shell)
        {
            CanManage = Can(Permissions.YearManage);
            CanPeriods = Can(Permissions.AssessmentPeriods);
            CanPriorities = Can(Permissions.PriorityCatalog);
            AddSubjectCommand = new RelayCommand(() => { if (Year != null && Do(() => Svc.AddSubject(T, Year.Info.Id, Grade, SubjectName, Applicable)) != null) { SubjectName = ""; LoadSubjects(); } }, () => CanManage);
            RetireSubjectCommand = new RelayCommand(() => { if (SelectedSubject != null && Do(() => Svc.RetireSubject(T, SelectedSubject.Info.Id)) != null) LoadSubjects(); }, () => CanManage);
            SubjectUpCommand = new RelayCommand(() => MoveSubject(-1), () => CanManage);
            SubjectDownCommand = new RelayCommand(() => MoveSubject(+1), () => CanManage);
            CopySubjectsCommand = new RelayCommand(CopySubjects, () => CanManage);
            AddPeriodCommand = new RelayCommand(AddPeriod, () => CanPeriods);
            RetirePeriodCommand = new RelayCommand(() => { if (SelectedPeriod != null && Do(() => Svc.RetirePeriod(T, SelectedPeriod.Info.Id)) != null) LoadPeriods(); }, () => CanPeriods);
            PeriodUpCommand = new RelayCommand(() => MovePeriod(-1), () => CanPeriods);
            PeriodDownCommand = new RelayCommand(() => MovePeriod(+1), () => CanPeriods);
            PresetTwoCommand = new RelayCommand(() => Preset(AssessmentPreset.SourceTwoPeriods), () => CanPeriods);
            PresetThreeCommand = new RelayCommand(() => Preset(AssessmentPreset.ThreeSeasons), () => CanPeriods);
            AddPriorityCommand = new RelayCommand(() => { if (Do(() => Svc.AddPriority(T, PriorityLabel)) != null) { PriorityLabel = ""; LoadPriorities(); } }, () => CanPriorities);
            RetirePriorityCommand = new RelayCommand(() => { if (SelectedPriority != null && Do(() => Svc.RetirePriority(T, SelectedPriority.Info.Id)) != null) LoadPriorities(); }, () => CanPriorities);
            PriorityUpCommand = new RelayCommand(() => MovePriority(-1), () => CanPriorities);
            PriorityDownCommand = new RelayCommand(() => MovePriority(+1), () => CanPriorities);
            Fill(Years, Load(() => Svc.ListYears(T), new YearInfo[0]).Select(y => new YearItem { Info = y }));
            Year = Years.FirstOrDefault(y => y.Info.State == AcademicYearState.Active) ?? Years.FirstOrDefault();
            if (CanPriorities) LoadPriorities();
            CanTalentCatalog = Can(Permissions.TalentCatalog);
            TalentPresetCommand = new RelayCommand(() => { if (Do(() => Svc.ApplyTalentPreset(T)) != null) LoadTalentCatalog(); }, () => CanTalentCatalog);
            AddTalentCategoryCommand = new RelayCommand(() => { if (Do(() => Svc.AddTalentCategory(T, TalentLabel)) != null) { TalentLabel = ""; LoadTalentCatalog(); } }, () => CanTalentCatalog);
            AddTalentOptionCommand = new RelayCommand(() => { if (SelectedTalentCategory != null && Do(() => Svc.AddTalentOption(T, SelectedTalentCategory.Info.Id, TalentLabel)) != null) { TalentLabel = ""; LoadTalentCatalog(); } }, () => CanTalentCatalog);
            RenameTalentCommand = new RelayCommand(RenameTalent, () => CanTalentCatalog);
            RetireTalentCommand = new RelayCommand(RetireTalent, () => CanTalentCatalog);
            TalentUpCommand = new RelayCommand(() => MoveTalent(-1), () => CanTalentCatalog);
            TalentDownCommand = new RelayCommand(() => MoveTalent(+1), () => CanTalentCatalog);
            if (CanTalentCatalog) LoadTalentCatalog();
        }

        public override string Title => Strings.CatalogsTitle;
        public bool CanManage { get; }
        public bool CanPeriods { get; }
        public bool CanPriorities { get; }

        // Talent catalog (Phase 4, Owner). An action applies to the selected option, or to the selected category when no option is selected.
        private TalentCategoryRow _talentCategory;
        private TalentOptionRow _talentOption;
        private string _talentLabel = "";
        public bool CanTalentCatalog { get; }
        public ObservableCollection<TalentCategoryRow> TalentCategoryList { get; } = new ObservableCollection<TalentCategoryRow>();
        public ObservableCollection<TalentOptionRow> TalentOptionList { get; } = new ObservableCollection<TalentOptionRow>();
        public TalentCategoryRow SelectedTalentCategory { get => _talentCategory; set { if (SetProperty(ref _talentCategory, value)) { Fill(TalentOptionList, value?.Info.Options.Select(o => new TalentOptionRow { Info = o }) ?? Enumerable.Empty<TalentOptionRow>()); SelectedTalentOption = null; } } }
        public TalentOptionRow SelectedTalentOption { get => _talentOption; set => SetProperty(ref _talentOption, value); }
        public string TalentLabel { get => _talentLabel; set => SetProperty(ref _talentLabel, value); }
        public ICommand TalentPresetCommand { get; }
        public ICommand AddTalentCategoryCommand { get; }
        public ICommand AddTalentOptionCommand { get; }
        public ICommand RenameTalentCommand { get; }
        public ICommand RetireTalentCommand { get; }
        public ICommand TalentUpCommand { get; }
        public ICommand TalentDownCommand { get; }

        private void LoadTalentCatalog()
        {
            var keepCategory = SelectedTalentCategory?.Info.Id;
            var keepOption = SelectedTalentOption?.Info.Id;
            Fill(TalentCategoryList, Load(() => Svc.ListTalentCatalog(T, includeRetired: true), new TalentCategoryInfo[0]).Select(k => new TalentCategoryRow { Info = k }));
            _talentCategory = null;
            SelectedTalentCategory = TalentCategoryList.FirstOrDefault(k => k.Info.Id == keepCategory) ?? TalentCategoryList.FirstOrDefault();
            SelectedTalentOption = TalentOptionList.FirstOrDefault(o => o.Info.Id == keepOption);
        }

        private void RenameTalent()
        {
            if (SelectedTalentOption != null) { if (Do(() => Svc.RenameTalentOption(T, SelectedTalentOption.Info.Id, TalentLabel)) != null) { TalentLabel = ""; LoadTalentCatalog(); } }
            else if (SelectedTalentCategory != null && Do(() => Svc.RenameTalentCategory(T, SelectedTalentCategory.Info.Id, TalentLabel)) != null) { TalentLabel = ""; LoadTalentCatalog(); }
        }

        private void RetireTalent()
        {
            if (SelectedTalentOption != null) { if (Do(() => Svc.RetireTalentOption(T, SelectedTalentOption.Info.Id)) != null) LoadTalentCatalog(); }
            else if (SelectedTalentCategory != null && Do(() => Svc.RetireTalentCategory(T, SelectedTalentCategory.Info.Id)) != null) LoadTalentCatalog();
        }

        private void MoveTalent(int delta)
        {
            if (SelectedTalentOption != null) { if (Do(() => Svc.MoveTalentOption(T, SelectedTalentOption.Info.Id, Math.Max(1, SelectedTalentOption.Info.Order + delta))) != null) LoadTalentCatalog(); }
            else if (SelectedTalentCategory != null && Do(() => Svc.MoveTalentCategory(T, SelectedTalentCategory.Info.Id, Math.Max(1, SelectedTalentCategory.Info.Order + delta))) != null) LoadTalentCatalog();
        }
        public IReadOnlyList<int> Grades => GradeChoices;
        public ObservableCollection<YearItem> Years { get; } = new ObservableCollection<YearItem>();
        public ObservableCollection<SubjectItem> Subjects { get; } = new ObservableCollection<SubjectItem>();
        public ObservableCollection<PeriodItem> PeriodList { get; } = new ObservableCollection<PeriodItem>();
        public ObservableCollection<PriorityItem> PriorityList { get; } = new ObservableCollection<PriorityItem>();

        public YearItem Year { get => _year; set { if (SetProperty(ref _year, value)) { LoadSubjects(); LoadPeriods(); } } }
        public int Grade { get => _grade; set { if (SetProperty(ref _grade, value)) LoadSubjects(); } }
        public SubjectItem SelectedSubject { get => _subject; set => SetProperty(ref _subject, value); }
        public PeriodItem SelectedPeriod
        {
            get => _period;
            set
            {
                if (!SetProperty(ref _period, value) || value == null) return;
                PeriodName = value.Info.Name; PeriodStart = FormatSolar(value.Info.Start); PeriodEnd = FormatSolar(value.Info.End);
            }
        }
        public PriorityItem SelectedPriority { get => _priority; set => SetProperty(ref _priority, value); }
        public string SubjectName { get => _subjectName; set => SetProperty(ref _subjectName, value); }
        public bool Applicable { get => _applicable; set => SetProperty(ref _applicable, value); }
        public string PeriodName { get => _periodName; set => SetProperty(ref _periodName, value); }
        public string PeriodStart { get => _periodStart; set => SetProperty(ref _periodStart, value); }
        public string PeriodEnd { get => _periodEnd; set => SetProperty(ref _periodEnd, value); }
        public string PriorityLabel { get => _priorityLabel; set => SetProperty(ref _priorityLabel, value); }

        public ICommand AddSubjectCommand { get; }
        public ICommand RetireSubjectCommand { get; }
        public ICommand SubjectUpCommand { get; }
        public ICommand SubjectDownCommand { get; }
        public ICommand CopySubjectsCommand { get; }
        public ICommand AddPeriodCommand { get; }
        public ICommand RetirePeriodCommand { get; }
        public ICommand PeriodUpCommand { get; }
        public ICommand PeriodDownCommand { get; }
        public ICommand PresetTwoCommand { get; }
        public ICommand PresetThreeCommand { get; }
        public ICommand AddPriorityCommand { get; }
        public ICommand RetirePriorityCommand { get; }
        public ICommand PriorityUpCommand { get; }
        public ICommand PriorityDownCommand { get; }

        private void LoadSubjects()
        {
            Subjects.Clear();
            if (Year != null) Fill(Subjects, Load(() => Svc.ListSubjects(T, Year.Info.Id, Grade), new SubjectOfferingInfo[0]).Select(x => new SubjectItem { Info = x }));
        }

        private void LoadPeriods()
        {
            PeriodList.Clear();
            if (Year != null) Fill(PeriodList, Load(() => Svc.ListPeriods(T, Year.Info.Id), new PeriodInfo[0]).Select(x => new PeriodItem { Info = x }));
        }

        private void LoadPriorities() => Fill(PriorityList, Load(() => Svc.ListPriorities(T, includeRetired: true), new PriorityInfo[0]).Select(x => new PriorityItem { Info = x }));

        private void MoveSubject(int delta)
        {
            if (SelectedSubject != null && Do(() => Svc.MoveSubject(T, SelectedSubject.Info.Id, Math.Max(1, SelectedSubject.Info.Order + delta))) != null) LoadSubjects();
        }

        private void MovePeriod(int delta)
        {
            if (SelectedPeriod != null && Do(() => Svc.MovePeriod(T, SelectedPeriod.Info.Id, Math.Max(1, SelectedPeriod.Info.Order + delta))) != null) LoadPeriods();
        }

        private void MovePriority(int delta)
        {
            if (SelectedPriority != null && Do(() => Svc.MovePriority(T, SelectedPriority.Info.Id, Math.Max(1, SelectedPriority.Info.Order + delta))) != null) LoadPriorities();
        }

        private void CopySubjects()
        {
            if (Year == null) { Error(Strings.SelectYearFirst); return; }
            var previous = Years.Where(y => y.Info.StartSolarYear < Year.Info.StartSolarYear).OrderByDescending(y => y.Info.StartSolarYear).FirstOrDefault();
            if (previous == null) { Error(Strings.School(SchoolErrors.NotFound)); return; }
            if (Do(() => Svc.CopySubjects(T, previous.Info.Id, Year.Info.Id)) != null) LoadSubjects();
        }

        private void AddPeriod()
        {
            if (Year == null) { Error(Strings.SelectYearFirst); return; }
            var a = ParseSolar(PeriodStart); var b = ParseSolar(PeriodEnd);
            if (a == null || b == null) { Error(Strings.InvalidDate); return; }
            if (Do(() => Svc.AddPeriod(T, Year.Info.Id, PeriodName, a.Value, b.Value)) != null) { PeriodName = PeriodStart = PeriodEnd = ""; LoadPeriods(); }
        }

        private void Preset(AssessmentPreset p)
        {
            if (Year == null) { Error(Strings.SelectYearFirst); return; }
            if (Do(() => Svc.ApplyPeriodPreset(T, Year.Info.Id, p)) != null) LoadPeriods();
        }

        public override void Clear() { Years.Clear(); Subjects.Clear(); PeriodList.Clear(); PriorityList.Clear(); TalentOptionList.Clear(); TalentCategoryList.Clear(); base.Clear(); }
    }

    // ---------------------------------------------------------------- students

    public sealed class StudentRow
    {
        public StudentListItem Item { get; set; }
        public string Name => Item.DisplayName;
        public string NationalId => Item.NationalIdDisplay ?? "—";
        public string Placement => Item.Grade.HasValue ? Strings.GradeName(Item.Grade.Value) + " · " + Item.ClassName : Strings.NoEnrollmentInYear;
        public string Sensitive => Item.TargetGroup.HasValue || Item.Priority != null ? Strings.TargetGroupName(Item.TargetGroup) + (Item.Priority != null ? " · " + Item.Priority : "") : "";
        public bool Pending => Item.DefaultsPending;
    }

    public sealed class StudentsViewModel : SchoolPageBase
    {
        private string _text = "", _first = "", _family = "", _father = "", _nid = "", _notes = "";
        private string _motherName = "", _motherEdu = "", _motherJob = "", _motherMobile = "", _fatherEdu = "", _fatherJob = "", _fatherMobile = "", _otherName = "", _otherMobile = "";
        private bool _nidUnknown = true, _ack, _recycle, _nidHidden, _pending;
        private YearItem _filterYear;
        private int? _filterGrade;
        private int _page, _total;
        private StudentRow _selected;
        private StudentDetail _detail;
        private EnrollmentInfo _enrollment;
        private ClassItem _class;
        private Choice<TargetGroupState> _targetGroup;
        private PriorityItem _priority;
        private Choice<GuardianRelation?> _followUp;
        private readonly ArmedAction _armed = new ArmedAction();

        private readonly WorkspacePageViewModel _workspace;

        public StudentsViewModel(Shell shell, WorkspacePageViewModel workspace = null, StudentListState state = null) : base(shell)
        {
            _workspace = workspace;
            CanOpenRecord = workspace != null && (Can(Permissions.AssessmentView) || Can(Permissions.SeasonView) || Can(Permissions.VisitView) || Can(Permissions.TalentView));
            OpenRecordCommand = new RelayCommand(OpenRecord, () => CanOpenRecord);
            CanCreate = Can(Permissions.StudentCreate);
            CanEdit = Can(Permissions.StudentEdit);
            CanDelete = Can(Permissions.StudentDeleteRestore);
            CanSeeSensitive = Can(Permissions.StudentSensitiveView);
            CanEditSensitive = Can(Permissions.StudentSensitiveEdit);
            SearchCommand = new RelayCommand(() => { _page = 0; Reload(); });
            PreviousCommand = new RelayCommand(() => { if (_page > 0) { _page--; Reload(); } });
            NextCommand = new RelayCommand(() => { if ((_page + 1) * SchoolService.MaxPageSize < _total) { _page++; Reload(); } });
            NewCommand = new RelayCommand(NewStudent, () => CanCreate);
            SaveCommand = new RelayCommand(Save, () => CanCreate || CanEdit);
            RemoveEnrollmentCommand = new RelayCommand(RemoveEnrollment, () => CanDelete);
            DeleteCommand = new RelayCommand(Delete, () => CanDelete);
            RestoreCommand = new RelayCommand(Restore, () => CanDelete);
            Fill(Years, Load(() => Svc.ListYears(T), new YearInfo[0]).Select(y => new YearItem { Info = y }));
            _filterYear = Years.FirstOrDefault(y => y.Info.State == AcademicYearState.Active) ?? Years.FirstOrDefault();
            TargetGroups = new[] { new Choice<TargetGroupState>(TargetGroupState.Unspecified, Strings.NotSpecified), new Choice<TargetGroupState>(TargetGroupState.Yes, Strings.Yes), new Choice<TargetGroupState>(TargetGroupState.No, Strings.No) };
            FollowUps = new[] { new Choice<GuardianRelation?>(null, Strings.NotSpecified), new Choice<GuardianRelation?>(GuardianRelation.Father, Strings.Father), new Choice<GuardianRelation?>(GuardianRelation.Mother, Strings.Mother), new Choice<GuardianRelation?>(GuardianRelation.Other, Strings.OtherGuardian) };
            GradeFilters = new[] { new Choice<int?>(null, Strings.AllGrades) }.Concat(GradeChoices.Select(g => new Choice<int?>(g, Strings.GradeName(g)))).ToList();
            if (CanSeeSensitive || CanEditSensitive)
                Fill(PriorityChoices, new[] { new PriorityItem { Info = new PriorityInfo { Id = Guid.Empty, Label = Strings.NotSpecified } } }
                    .Concat(Load(() => Svc.ListPriorities(T, includeRetired: true), new PriorityInfo[0]).Select(p => new PriorityItem { Info = p })));
            if (state != null)
            {
                _filterYear = Years.FirstOrDefault(y => y.Info.Id == state.YearId) ?? _filterYear;
                _text = state.SearchText ?? "";
            }
            NewStudent();
            Reload();
            if (state?.StudentId != null)
            {
                var back = Rows.FirstOrDefault(r => r.Item.StudentId == state.StudentId);
                if (back != null) Selected = back;
            }
        }

        public bool CanOpenRecord { get; }
        public ICommand OpenRecordCommand { get; }
        public bool NoRows => Rows.Count == 0;

        /// <summary>The record belongs to one enrollment: the selected student's enrollment in the filtered year.</summary>
        private void OpenRecord()
        {
            if (_detail == null || _enrollment == null) { Error(Strings.OpenRecordNeedsEnrollment); return; }
            _workspace.ShowStudentRecord(_detail.Id, _enrollment.Id, new StudentListState { YearId = FilterYear?.Info.Id, SearchText = SearchText, StudentId = _detail.Id });
        }

        public override string Title => Strings.StudentsTitle;
        public bool CanCreate { get; }
        public bool CanEdit { get; }
        public bool CanDelete { get; }
        public bool CanSeeSensitive { get; }
        public bool CanEditSensitive { get; }
        public bool ShowSensitive => CanSeeSensitive || CanEditSensitive;
        public ObservableCollection<YearItem> Years { get; } = new ObservableCollection<YearItem>();
        public ObservableCollection<StudentRow> Rows { get; } = new ObservableCollection<StudentRow>();
        public ObservableCollection<ClassItem> ClassChoices { get; } = new ObservableCollection<ClassItem>();
        public ObservableCollection<PriorityItem> PriorityChoices { get; } = new ObservableCollection<PriorityItem>();
        public IReadOnlyList<Choice<TargetGroupState>> TargetGroups { get; }
        public IReadOnlyList<Choice<GuardianRelation?>> FollowUps { get; }
        public IReadOnlyList<Choice<int?>> GradeFilters { get; }

        public string SearchText { get => _text; set => SetProperty(ref _text, value); }
        public YearItem FilterYear { get => _filterYear; set { if (SetProperty(ref _filterYear, value)) { _page = 0; Reload(); LoadClassChoices(); ShowEnrollment(); } } }
        public Choice<int?> FilterGrade { get => GradeFilters.First(g => g.Value == _filterGrade); set { _filterGrade = value?.Value; OnPropertyChanged(); _page = 0; Reload(); } }
        public bool RecycleBin { get => _recycle; set { if (SetProperty(ref _recycle, value)) { _page = 0; Reload(); } } }
        public string PageText => Strings.Total + _total.ToString(CultureInfo.InvariantCulture);
        public StudentRow Selected { get => _selected; set { if (SetProperty(ref _selected, value)) Open(value); } }

        public bool IsNew => _detail == null;
        public bool IsDeleted => _detail?.DeletedUtc != null;
        public bool HasEnrollment => _enrollment != null;
        public bool EnrollmentRemoved => _enrollment?.Removed == true;
        public string FirstName { get => _first; set => SetProperty(ref _first, value); }
        public string FamilyName { get => _family; set => SetProperty(ref _family, value); }
        public string FatherName { get => _father; set => SetProperty(ref _father, value); }
        public string NationalIdText { get => _nid; set { if (SetProperty(ref _nid, value) && !string.IsNullOrWhiteSpace(value)) NationalIdUnknown = false; } }
        public bool NationalIdUnknown { get => _nidUnknown; set => SetProperty(ref _nidUnknown, value); }
        public bool AcknowledgeCheckDigit { get => _ack; set => SetProperty(ref _ack, value); }
        public bool NationalIdHidden { get => _nidHidden; private set { SetProperty(ref _nidHidden, value); OnPropertyChanged(nameof(NationalIdEditable)); } }
        public bool NationalIdEditable => !_nidHidden;
        public ClassItem EnrollClass { get => _class; set => SetProperty(ref _class, value); }
        public string Notes { get => _notes; set => SetProperty(ref _notes, value); }
        public string MotherName { get => _motherName; set => SetProperty(ref _motherName, value); }
        public string MotherEducation { get => _motherEdu; set => SetProperty(ref _motherEdu, value); }
        public string MotherOccupation { get => _motherJob; set => SetProperty(ref _motherJob, value); }
        public string MotherMobile { get => _motherMobile; set => SetProperty(ref _motherMobile, value); }
        public string FatherEducation { get => _fatherEdu; set => SetProperty(ref _fatherEdu, value); }
        public string FatherOccupation { get => _fatherJob; set => SetProperty(ref _fatherJob, value); }
        public string FatherMobile { get => _fatherMobile; set => SetProperty(ref _fatherMobile, value); }
        public string OtherName { get => _otherName; set => SetProperty(ref _otherName, value); }
        public string OtherMobile { get => _otherMobile; set => SetProperty(ref _otherMobile, value); }
        public Choice<GuardianRelation?> FollowUp { get => _followUp; set => SetProperty(ref _followUp, value); }
        public Choice<TargetGroupState> TargetGroup { get => _targetGroup; set => SetProperty(ref _targetGroup, value); }
        public PriorityItem Priority { get => _priority; set => SetProperty(ref _priority, value); }
        public bool DefaultsPending { get => _pending; set => SetProperty(ref _pending, value); }
        public bool ConfirmDefaultsChecked { get; set; }

        public ICommand SearchCommand { get; }
        public ICommand PreviousCommand { get; }
        public ICommand NextCommand { get; }
        public ICommand NewCommand { get; }
        public ICommand SaveCommand { get; }
        public ICommand RemoveEnrollmentCommand { get; }
        public ICommand DeleteCommand { get; }
        public ICommand RestoreCommand { get; }

        private void Reload()
        {
            var page = RecycleBin
                ? Load(() => Svc.RecycleBin(T, _page, SchoolService.MaxPageSize), null)
                : Load(() => Svc.Search(T, new StudentQuery { Text = SearchText, YearId = FilterYear?.Info.Id, Grade = _filterGrade, IncludeSensitive = CanSeeSensitive, Page = _page, PageSize = SchoolService.MaxPageSize }), null);
            Fill(Rows, page?.Items.Select(i => new StudentRow { Item = i }) ?? Enumerable.Empty<StudentRow>());
            _total = page?.Total ?? 0;
            OnPropertyChanged(nameof(PageText)); OnPropertyChanged(nameof(NoRows));
        }

        private void LoadClassChoices()
        {
            ClassChoices.Clear();
            if (FilterYear != null) Fill(ClassChoices, Load(() => Svc.ListClasses(T, FilterYear.Info.Id), new ClassInfo[0]).Select(k => new ClassItem { Info = k }));
        }

        private void NewStudent()
        {
            _armed.Reset();
            _detail = null; _enrollment = null; _selected = null;
            OnPropertyChanged(nameof(Selected));
            FirstName = FamilyName = FatherName = NationalIdText = Notes = "";
            NationalIdUnknown = true; AcknowledgeCheckDigit = false; NationalIdHidden = false;
            LoadClassChoices();
            EnrollClass = ClassChoices.FirstOrDefault();
            SetGuardians(null);
            TargetGroup = TargetGroups[0]; Priority = PriorityChoices.FirstOrDefault(); FollowUp = FollowUps[0]; DefaultsPending = false;
            NotifyState();
        }

        private void Open(StudentRow row)
        {
            _armed.Reset();
            if (row == null) return;
            _detail = Load(() => Svc.GetStudent(T, row.Item.StudentId), null);
            if (_detail == null) { NewStudent(); return; }
            FirstName = _detail.FirstName ?? _detail.FullName; FamilyName = _detail.FamilyName ?? ""; FatherName = _detail.FatherName ?? "";
            NationalIdUnknown = _detail.NationalIdUnknown;
            NationalIdHidden = !_detail.NationalIdUnknown && !_detail.NationalIdFullyVisible;
            NationalIdText = NationalIdHidden ? _detail.NationalIdDisplay : _detail.NationalIdDisplay ?? "";
            NationalIdUnknown = _detail.NationalIdUnknown;
            AcknowledgeCheckDigit = _detail.CheckDigitAcknowledged;
            ShowEnrollment();
        }

        private void ShowEnrollment()
        {
            if (_detail == null) { NotifyState(); return; }
            LoadClassChoices();
            _enrollment = _detail.Enrollments?.FirstOrDefault(e => FilterYear != null && e.YearId == FilterYear.Info.Id);
            EnrollClass = ClassChoices.FirstOrDefault(k => _enrollment != null && k.Info.Id == _enrollment.ClassId) ?? ClassChoices.FirstOrDefault();
            Notes = _enrollment?.Notes ?? "";
            SetGuardians(_enrollment);
            FollowUp = FollowUps.First(f => f.Value == _enrollment?.FollowUpGuardian);
            TargetGroup = TargetGroups.First(t => t.Value == (_enrollment?.TargetGroup ?? TargetGroupState.Unspecified));
            Priority = PriorityChoices.FirstOrDefault(p => p.Info.Id == (_enrollment?.PriorityId ?? Guid.Empty)) ?? PriorityChoices.FirstOrDefault();
            DefaultsPending = _enrollment?.DefaultsPending == true;
            NotifyState();
        }

        private void SetGuardians(EnrollmentInfo e)
        {
            GuardianInfo G(GuardianRelation r) => e?.Guardians?.FirstOrDefault(g => g.Relation == r);
            var m = G(GuardianRelation.Mother); var f = G(GuardianRelation.Father); var o = G(GuardianRelation.Other);
            MotherName = m?.Name ?? ""; MotherEducation = m?.Education ?? ""; MotherOccupation = m?.Occupation ?? ""; MotherMobile = m?.Mobile ?? "";
            FatherEducation = f?.Education ?? ""; FatherOccupation = f?.Occupation ?? ""; FatherMobile = f?.Mobile ?? "";
            OtherName = o?.Name ?? ""; OtherMobile = o?.Mobile ?? "";
        }

        private void NotifyState()
        {
            OnPropertyChanged(nameof(IsNew)); OnPropertyChanged(nameof(IsDeleted)); OnPropertyChanged(nameof(HasEnrollment)); OnPropertyChanged(nameof(EnrollmentRemoved));
        }

        private StudentInput Identity() => new StudentInput
        {
            FirstName = FirstName, FamilyName = FamilyName, FatherName = FatherName,
            NationalId = NationalIdUnknown ? null : NationalIdText, NationalIdUnknown = NationalIdUnknown, AcknowledgeInvalidCheckDigit = AcknowledgeCheckDigit,
            KeepNationalId = NationalIdHidden,
        };

        private EnrollmentInput AnnualFacts() => new EnrollmentInput
        {
            YearId = FilterYear?.Info.Id ?? Guid.Empty, ClassId = EnrollClass?.Info.Id ?? Guid.Empty, Notes = Notes, FollowUpGuardian = FollowUp?.Value,
            SetSensitive = CanEditSensitive, TargetGroup = TargetGroup?.Value ?? TargetGroupState.Unspecified,
            PriorityId = Priority == null || Priority.Info.Id == Guid.Empty ? (Guid?)null : Priority.Info.Id,
            ConfirmDefaults = ConfirmDefaultsChecked,
            Guardians = new List<GuardianInput>
            {
                new GuardianInput { Relation = GuardianRelation.Father, Education = FatherEducation, Occupation = FatherOccupation, Mobile = FatherMobile },
                new GuardianInput { Relation = GuardianRelation.Mother, Name = MotherName, Education = MotherEducation, Occupation = MotherOccupation, Mobile = MotherMobile },
                new GuardianInput { Relation = GuardianRelation.Other, Name = OtherName, Mobile = OtherMobile },
            },
        };

        protected override void OnFailed(SchoolResult r)
        {
            // A duplicate national ID opens the existing record for review (never merged automatically).
            if ((r.Error == SchoolErrors.NationalIdDuplicate || r.Error == SchoolErrors.NationalIdDuplicateDeleted) && r.Id != Guid.Empty)
            {
                var msg = Message;
                Open(new StudentRow { Item = new StudentListItem { StudentId = r.Id } });
                Error(msg + " " + Strings.ReviewExisting);
            }
        }

        private void Save()
        {
            if (_detail == null)
            {
                var id = Do(() => Svc.CreateStudent(T, Identity(), AnnualFacts()));
                if (id != null) { Reload(); Open(new StudentRow { Item = new StudentListItem { StudentId = id.Value } }); }
                return;
            }
            var sid = _detail.Id;
            if (CanEdit && Do(() => Svc.UpdateStudent(T, sid, Identity())) == null) return;
            if (_enrollment == null)
            {
                if (FilterYear != null && EnrollClass != null && Do(() => Svc.Enroll(T, sid, AnnualFacts())) == null) return;
            }
            else if (!_enrollment.Removed && Do(() => Svc.UpdateEnrollment(T, _enrollment.Id, AnnualFacts())) == null) return;
            ConfirmDefaultsChecked = false;
            OnPropertyChanged(nameof(ConfirmDefaultsChecked));
            Reload();
            Open(new StudentRow { Item = new StudentListItem { StudentId = sid } });
            Success(Strings.Saved);
        }

        private void RemoveEnrollment()
        {
            if (_enrollment == null || _detail == null) return;
            if (!_armed.Confirm("remove-" + _enrollment.Id)) { Error(Strings.ConfirmRemoveEnrollment); return; }
            var sid = _detail.Id;
            if (Do(() => Svc.RemoveEnrollment(T, _enrollment.Id)) != null) { Reload(); Open(new StudentRow { Item = new StudentListItem { StudentId = sid } }); }
        }

        private void Delete()
        {
            if (_detail == null) return;
            if (!_armed.Confirm("delete-" + _detail.Id)) { Error(Strings.ConfirmDeleteStudent); return; }
            if (Do(() => Svc.DeleteStudent(T, _detail.Id)) != null) { Reload(); NewStudent(); }
        }

        private void Restore()
        {
            if (_detail == null) return;
            var sid = _detail.Id;
            Guid? r = _detail.DeletedUtc != null ? Do(() => Svc.RestoreStudent(T, sid))
                    : _enrollment?.Removed == true ? Do(() => Svc.RestoreEnrollment(T, _enrollment.Id)) : null;
            if (r != null) { Reload(); Open(new StudentRow { Item = new StudentListItem { StudentId = sid } }); }
        }

        public override void Clear()
        {
            Rows.Clear(); Years.Clear(); ClassChoices.Clear(); PriorityChoices.Clear();
            _detail = null; _enrollment = null;
            _first = _family = _father = _nid = _notes = _motherName = _motherEdu = _motherJob = _motherMobile = _fatherEdu = _fatherJob = _fatherMobile = _otherName = _otherMobile = "";
            base.Clear();
        }
    }

    // ---------------------------------------------------------------- promotion

    public sealed class PromotionRow : ObservableObject
    {
        private bool _include = true;
        private Choice<PromotionDecision> _decision;
        private ClassItem _target;
        private string _outcome = "";

        public StudentListItem Item { get; set; }
        public string Name => Item.DisplayName;
        public string From => Item.Grade.HasValue ? Strings.GradeName(Item.Grade.Value) + " · " + Item.ClassName : "";
        public IReadOnlyList<Choice<PromotionDecision>> Decisions { get; set; }
        public ObservableCollection<ClassItem> Targets { get; } = new ObservableCollection<ClassItem>();
        public bool Include { get => _include; set => SetProperty(ref _include, value); }
        public Choice<PromotionDecision> Decision { get => _decision; set => SetProperty(ref _decision, value); }
        public ClassItem TargetClass { get => _target; set => SetProperty(ref _target, value); }
        public string Outcome { get => _outcome; set => SetProperty(ref _outcome, value); }
    }

    public sealed class PromotionViewModel : SchoolPageBase
    {
        private YearItem _source, _target;
        private Guid _operationId = Guid.Empty;
        private string _previewKey;
        private bool _committed;
        private readonly ArmedAction _armed = new ArmedAction();
        private static readonly PromotionDecision[] AllDecisions = { PromotionDecision.Promote, PromotionDecision.Repeat, PromotionDecision.Complete, PromotionDecision.Withdraw, PromotionDecision.TransferOut };

        public PromotionViewModel(Shell shell) : base(shell)
        {
            LoadCommand = new RelayCommand(LoadRows);
            PreviewCommand = new RelayCommand(Preview, () => !_committed && Rows.Count > 0);
            CommitCommand = new RelayCommand(Commit, () => !_committed && _operationId != Guid.Empty);
            Fill(Years, Load(() => Svc.ListYears(T), new YearInfo[0]).Select(y => new YearItem { Info = y }));
            _source = Years.FirstOrDefault(y => y.Info.State == AcademicYearState.Active) ?? Years.FirstOrDefault();
            _target = Years.Where(y => _source != null && y.Info.StartSolarYear == _source.Info.StartSolarYear + 1).FirstOrDefault();
        }

        public override string Title => Strings.PromotionTitle;
        public ObservableCollection<YearItem> Years { get; } = new ObservableCollection<YearItem>();
        public ObservableCollection<PromotionRow> Rows { get; } = new ObservableCollection<PromotionRow>();
        public YearItem SourceYear { get => _source; set { if (SetProperty(ref _source, value)) Reset(); } }
        public YearItem TargetYear { get => _target; set { if (SetProperty(ref _target, value)) Reset(); } }
        public ICommand LoadCommand { get; }
        public RelayCommand PreviewCommand { get; }
        public RelayCommand CommitCommand { get; }
        /// <summary>After a commit the page shows only the result: no pending preview, no second submit, until the list is loaded again.</summary>
        public bool IsCommitted => _committed;
        public bool NoRows => Rows.Count == 0;
        public bool CanEditRows => !_committed;

        private void Reset() { Rows.Clear(); _operationId = Guid.Empty; _previewKey = null; _armed.Reset(); SetCommitted(false); }

        private void SetCommitted(bool value)
        {
            _committed = value;
            OnPropertyChanged(nameof(IsCommitted)); OnPropertyChanged(nameof(NoRows)); OnPropertyChanged(nameof(CanEditRows));
            PreviewCommand.NotifyCanExecuteChanged(); CommitCommand.NotifyCanExecuteChanged();
        }

        private void LoadRows()
        {
            Reset();
            if (SourceYear == null || TargetYear == null) { Error(Strings.SelectYearFirst); return; }
            var targets = Load(() => Svc.ListClasses(T, TargetYear.Info.Id), new ClassInfo[0]).Select(k => new ClassItem { Info = k }).ToList();
            var decisions = AllDecisions.Select(d => new Choice<PromotionDecision>(d, Strings.DecisionName(d))).ToList();
            for (int page = 0; ; page++)
            {
                var p = Load(() => Svc.Search(T, new StudentQuery { YearId = SourceYear.Info.Id, Page = page, PageSize = SchoolService.MaxPageSize }), null);
                if (p == null) return;
                foreach (var i in p.Items.Where(x => x.EnrollmentId.HasValue))
                {
                    int g = i.Grade ?? 1;
                    var row = new PromotionRow { Item = i, Decisions = decisions, Decision = decisions[g == 6 ? 2 : 0] };
                    foreach (var k in targets) row.Targets.Add(k);
                    row.TargetClass = g == 6 ? null : targets.FirstOrDefault(k => k.Info.Grade == g + 1);
                    Rows.Add(row);
                }
                if ((page + 1) * p.PageSize >= p.Total) break;
            }
            Message = null;
            SetCommitted(false);
        }

        private List<PromotionRequestInput> Requests() => Rows.Where(r => r.Include).Select(r => new PromotionRequestInput
        {
            SourceEnrollmentId = r.Item.EnrollmentId.Value, Decision = r.Decision.Value,
            TargetClassId = r.Decision.Value == PromotionDecision.Promote || r.Decision.Value == PromotionDecision.Repeat ? r.TargetClass?.Info.Id : null,
        }).ToList();

        private static string Key(IEnumerable<PromotionRequestInput> list) =>
            string.Join(";", list.Select(q => q.SourceEnrollmentId.ToString("N") + ":" + (int)q.Decision + ":" + (q.TargetClassId?.ToString("N") ?? "")));

        private void Preview()
        {
            if (SourceYear == null || TargetYear == null) { Error(Strings.SelectYearFirst); return; }
            _armed.Reset();
            var req = Requests();
            var p = Load(() => Svc.PreviewPromotion(T, SourceYear.Info.Id, TargetYear.Info.Id, req), null);
            if (p == null) return;
            if (p.Error != null) { Error(Strings.School(p.Error)); return; }
            foreach (var row in Rows) row.Outcome = "";
            foreach (var i in p.Items)
            {
                var row = Rows.FirstOrDefault(r => r.Item.EnrollmentId == i.SourceEnrollmentId);
                if (row != null) row.Outcome = Strings.Outcome(i.Outcome, i.ConflictCode);
            }
            var key = Key(req);
            if (key != _previewKey) { _previewKey = key; _operationId = Guid.NewGuid(); } // same list keeps its idempotency id
            CommitCommand.NotifyCanExecuteChanged();
            if (p.HasConflicts) Error(Strings.School(SchoolErrors.PromotionConflicts)); else Success(Strings.Preview);
        }

        private void Commit()
        {
            var req = Requests();
            if (_operationId == Guid.Empty || Key(req) != _previewKey) { Error(Strings.PreviewFirst); return; }
            if (!_armed.Confirm(_operationId)) { Error(Strings.ConfirmCommit); return; }
            try
            {
                var r = Svc.CommitPromotion(T, _operationId, SourceYear.Info.Id, TargetYear.Info.Id, req);
                if (!r.Ok) { Error(Strings.School(r.Error)); return; }
                foreach (var row in Rows) row.Outcome = row.Include ? Strings.Committed : "";
                _operationId = Guid.Empty; _previewKey = null; _armed.Reset();
                SetCommitted(true);
                Success((r.AlreadyCommitted ? Strings.PromotionAlreadyDone : Strings.PromotionDone + r.Created.ToString(CultureInfo.InvariantCulture)) + " " + Strings.PromotionCommittedState);
            }
            catch (Exception ex) when (ex is UnauthorizedOperationException || ex is SessionExpiredException) { Error(Strings.NotAllowed); }
        }

        public override void Clear() { Rows.Clear(); Years.Clear(); base.Clear(); }
    }
}
