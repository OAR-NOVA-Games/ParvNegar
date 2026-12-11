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
    /// <summary>Where the student list was when a record was opened, so "back" returns to the same year, filter and student.</summary>
    public sealed class StudentListState
    {
        public Guid? YearId { get; set; }
        public string SearchText { get; set; }
        public Guid? StudentId { get; set; }
    }

    // ---------------------------------------------------------------- assessment sheet rows

    public sealed class PeriodHeader
    {
        public PeriodInfo Info { get; set; }
        public string Name => Info.Retired ? Info.Name + " — " + Strings.RetiredVersion : Info.Name;
        public string Range => Strings.SolarRange(Info.Start, Info.End);
    }

    public sealed class AssessmentCellItem : ObservableObject
    {
        private Choice<AssessmentLevel?> _level;
        private readonly Action _changed;

        public AssessmentCellItem(Guid offering, Guid period, IReadOnlyList<Choice<AssessmentLevel?>> levels, AssessmentLevel? value, bool editable, string name, Action changed)
        {
            Offering = offering; Period = period; Levels = levels; Editable = editable; AccessibleName = name; _changed = changed;
            _level = levels.First(l => l.Value == value);
        }

        public Guid Offering { get; }
        public Guid Period { get; }
        public IReadOnlyList<Choice<AssessmentLevel?>> Levels { get; }
        public bool Editable { get; }
        public string AccessibleName { get; }
        public Choice<AssessmentLevel?> Level { get => _level; set { if (value != null && SetProperty(ref _level, value)) _changed(); } }
    }

    public sealed class AssessmentRowItem : ObservableObject
    {
        private string _remark;
        private readonly Action _changed;

        public AssessmentRowItem(SubjectOfferingInfo info, int number, bool sheetWritable, string remark, Action changed)
        {
            Info = info; Number = PersianText.ToPersianDigits(number.ToString(CultureInfo.InvariantCulture)); _remark = remark ?? ""; _changed = changed;
            Editable = sheetWritable && info.Applicable && !info.Retired;
        }

        public SubjectOfferingInfo Info { get; }
        public string Number { get; }
        public string Name => Info.Name;
        public string Note => Info.Retired ? Strings.RetiredVersion : !Info.Applicable ? Strings.SheetSubjectNotApplicable : "";
        public bool HasNote => Note.Length > 0;
        public bool Editable { get; }
        public ObservableCollection<AssessmentCellItem> Cells { get; } = new ObservableCollection<AssessmentCellItem>();
        public string Remark { get => _remark; set { if (SetProperty(ref _remark, value ?? "")) _changed(); } }
        public string RemarkName => Strings.Remarks + " — " + Info.Name;
    }

    public sealed class SeasonItem : ObservableObject
    {
        private Choice<int> _state;
        private string _text;
        private readonly Action _changed;

        public SeasonItem(Season season, IReadOnlyList<Choice<int>> states, SeasonEntry entry, bool editable, Action changed)
        {
            Season = season; States = states; Editable = editable; _changed = changed;
            _state = states[entry == null ? 0 : entry.NotApplicable ? 2 : 1];
            _text = entry?.Text ?? "";
        }

        public Season Season { get; }
        public string Name => Strings.SeasonName(Season);
        public IReadOnlyList<Choice<int>> States { get; }
        public bool Editable { get; }
        public Choice<int> State { get => _state; set { if (value != null && SetProperty(ref _state, value)) { OnPropertyChanged(nameof(TextEnabled)); _changed(); } } }
        public bool TextEnabled => Editable && _state.Value == 1;
        public string Text { get => _text; set { if (SetProperty(ref _text, value ?? "")) _changed(); } }
    }

    public sealed class TalentOptionItem : ObservableObject
    {
        private bool _selected;
        private readonly Action _changed;

        public TalentOptionItem(TalentOptionInfo info, bool selected, bool editable, Action changed)
        {
            Info = info; _selected = selected; Editable = editable && !info.Retired; _changed = changed;
        }

        public TalentOptionInfo Info { get; }
        public string Label => Info.Retired ? Info.Label + Strings.TalentRetired : Info.Label;
        public bool Editable { get; }
        public bool Selected { get => _selected; set { if (SetProperty(ref _selected, value)) _changed(); } }
    }

    public sealed class TalentCategoryItem
    {
        public TalentCategoryInfo Info { get; set; }
        public string Label => Info.Retired ? Info.Label + Strings.TalentRetired : Info.Label;
        public ObservableCollection<TalentOptionItem> Options { get; } = new ObservableCollection<TalentOptionItem>();
    }

    // ---------------------------------------------------------------- the record page

    /// <summary>
    /// One student's annual record (Phase 4): assessment sheet, seasonal status, visit texts and talent form, each shown only with its
    /// own view permission and editable only with view + edit and a writable record. Every section keeps its loaded version, shows
    /// unsaved changes, and saves or cancels on its own; the service refuses stale saves. Nothing here opens a modal dialog, so the
    /// session can always lock; a lock clears the page and its unsaved text.
    /// </summary>
    public sealed class StudentRecordViewModel : SchoolPageBase
    {
        private readonly WorkspacePageViewModel _workspace;
        private readonly StudentListState _back;
        private readonly Guid _enrollmentId;
        private readonly ArmedAction _leave = new ArmedAction();
        private string _assessmentKey, _seasonKey, _visitKey, _talentKey;
        private int _assessmentVersion, _seasonVersion, _visitVersion, _talentVersion;
        private string _behavior = "", _analysis = "", _followUp = "", _visit = "";
        private bool _talentCompleted, _loading;
        private int _selectedTab;
        private RecordContext _context;

        public static readonly IReadOnlyList<Choice<AssessmentLevel?>> LevelChoices = new[]
        {
            new Choice<AssessmentLevel?>(null, Strings.LevelUnrecorded),
            new Choice<AssessmentLevel?>(AssessmentLevel.VeryGood, Strings.LevelVeryGood),
            new Choice<AssessmentLevel?>(AssessmentLevel.Good, Strings.LevelGood),
            new Choice<AssessmentLevel?>(AssessmentLevel.Acceptable, Strings.LevelAcceptable),
            new Choice<AssessmentLevel?>(AssessmentLevel.NeedsMoreEffort, Strings.LevelNeedsEffort),
            new Choice<AssessmentLevel?>(AssessmentLevel.NotApplicable, Strings.LevelNotApplicable),
        };

        public static readonly IReadOnlyList<Choice<int>> SeasonStates = new[]
        {
            new Choice<int>(0, Strings.SeasonUnset), new Choice<int>(1, Strings.SeasonEntered), new Choice<int>(2, Strings.SeasonNotApplicable),
        };

        public StudentRecordViewModel(Shell shell, WorkspacePageViewModel workspace, Guid studentId, Guid enrollmentId, StudentListState back) : base(shell)
        {
            _workspace = workspace; _back = back; _enrollmentId = enrollmentId;
            ShowAssessment = Can(Permissions.AssessmentView);
            ShowSeasons = Can(Permissions.SeasonView);
            ShowVisits = Can(Permissions.VisitView);
            ShowTalents = Can(Permissions.TalentView);
            BackCommand = new RelayCommand(Back);
            SaveAssessmentCommand = new RelayCommand(SaveAssessment, () => CanEditAssessment);
            CancelAssessmentCommand = new RelayCommand(() => { LoadAssessment(); Message = null; });
            SaveSeasonsCommand = new RelayCommand(SaveSeasons, () => CanEditSeasons);
            CancelSeasonsCommand = new RelayCommand(() => { LoadSeasons(); Message = null; });
            SaveVisitsCommand = new RelayCommand(SaveVisits, () => CanEditVisits);
            CancelVisitsCommand = new RelayCommand(() => { LoadVisits(); Message = null; });
            SaveTalentsCommand = new RelayCommand(SaveTalents, () => CanEditTalents);
            CancelTalentsCommand = new RelayCommand(() => { LoadTalents(); Message = null; });

            var student = Load(() => Svc.GetStudent(T, studentId), null);
            var enrollment = student?.Enrollments.FirstOrDefault(e => e.Id == enrollmentId);
            if (student == null || enrollment == null) { Error(Strings.RecordNotFound); return; }
            StudentName = enrollment.SnapshotStudentName ?? student.FullName;
            FatherName = string.IsNullOrEmpty(student.FatherName) ? "—" : student.FatherName;
            NationalIdText = student.NationalIdUnknown ? Strings.Unknown : student.NationalIdDisplay;
            YearText = enrollment.YearLabel;
            ClassText = Strings.GradeName(enrollment.Grade) + " · " + enrollment.ClassName;
            TeacherText = string.IsNullOrEmpty(enrollment.TeacherName) ? "—" : enrollment.TeacherName;
            Reload();
            SelectedTab = ShowAssessment ? 0 : ShowSeasons ? 1 : ShowVisits ? 2 : 3;
        }

        public override string Title => Strings.RecordTitle;
        public string StudentName { get; private set; }
        public string FatherName { get; private set; }
        public string NationalIdText { get; private set; }
        public string YearText { get; private set; }
        public string ClassText { get; private set; }
        public string TeacherText { get; private set; }
        public string LockText => _context?.LockReason == null ? null : Strings.RecordReadOnly + Strings.School(_context.LockReason);
        public bool IsReadOnly => _context != null && !_context.Writable;
        public bool NoAccess => !(ShowAssessment || ShowSeasons || ShowVisits || ShowTalents);
        public int SelectedTab { get => _selectedTab; set => SetProperty(ref _selectedTab, value); }

        public bool ShowAssessment { get; }
        public bool ShowSeasons { get; }
        public bool ShowVisits { get; }
        public bool ShowTalents { get; }
        private bool Writable => _context?.Writable == true;
        public bool CanEditAssessment => ShowAssessment && Writable && Can(Permissions.AssessmentEdit);
        public bool CanEditSeasons => ShowSeasons && Writable && Can(Permissions.SeasonEdit);
        public bool CanEditVisits => ShowVisits && Writable && Can(Permissions.VisitEdit);
        public bool CanEditTalents => ShowTalents && Writable && Can(Permissions.TalentEdit);

        // assessment
        public ObservableCollection<PeriodHeader> Periods { get; } = new ObservableCollection<PeriodHeader>();
        public ObservableCollection<AssessmentRowItem> Rows { get; } = new ObservableCollection<AssessmentRowItem>();
        public bool NoSubjects => ShowAssessment && Rows.Count == 0;
        public bool NoPeriods => ShowAssessment && Periods.Count == 0;
        public string Behavior { get => _behavior; set { if (SetProperty(ref _behavior, value ?? "")) Changed(); } }
        public string Analysis { get => _analysis; set { if (SetProperty(ref _analysis, value ?? "")) Changed(); } }
        public bool AssessmentDirty => _assessmentKey != null && AssessmentKey() != _assessmentKey;
        public string AssessmentVersionText => Strings.VersionLabel + PersianText.ToPersianDigits(_assessmentVersion.ToString(CultureInfo.InvariantCulture));

        // seasons
        public ObservableCollection<SeasonItem> Seasons { get; } = new ObservableCollection<SeasonItem>();
        public bool SeasonsDirty => _seasonKey != null && SeasonKey() != _seasonKey;

        // visits
        public string FollowUp { get => _followUp; set { if (SetProperty(ref _followUp, value ?? "")) Changed(); } }
        public string Visit { get => _visit; set { if (SetProperty(ref _visit, value ?? "")) Changed(); } }
        public bool VisitsDirty => _visitKey != null && VisitKey() != _visitKey;

        // talents
        public ObservableCollection<TalentCategoryItem> TalentCategories { get; } = new ObservableCollection<TalentCategoryItem>();
        public bool TalentCompleted { get => _talentCompleted; set { if (SetProperty(ref _talentCompleted, value)) { if (!value) foreach (var o in TalentCategories.SelectMany(k => k.Options).Where(o => o.Editable)) o.Selected = false; OnPropertyChanged(nameof(TalentNotStarted)); Changed(); } } }
        public bool TalentNotStarted => ShowTalents && !_talentCompleted;
        public bool NoTalentCatalog => ShowTalents && TalentCategories.Count == 0;
        public bool TalentsDirty => _talentKey != null && TalentKey() != _talentKey;
        public bool AnyDirty => AssessmentDirty || SeasonsDirty || VisitsDirty || TalentsDirty;

        public ICommand BackCommand { get; }
        public RelayCommand SaveAssessmentCommand { get; }
        public ICommand CancelAssessmentCommand { get; }
        public RelayCommand SaveSeasonsCommand { get; }
        public ICommand CancelSeasonsCommand { get; }
        public RelayCommand SaveVisitsCommand { get; }
        public ICommand CancelVisitsCommand { get; }
        public RelayCommand SaveTalentsCommand { get; }
        public ICommand CancelTalentsCommand { get; }

        private void Reload()
        {
            LoadAssessment(); LoadSeasons(); LoadVisits(); LoadTalents();
            OnPropertyChanged(string.Empty);
        }

        private void Changed()
        {
            if (_loading) return;
            _leave.Reset();
            OnPropertyChanged(nameof(AssessmentDirty)); OnPropertyChanged(nameof(SeasonsDirty)); OnPropertyChanged(nameof(VisitsDirty));
            OnPropertyChanged(nameof(TalentsDirty)); OnPropertyChanged(nameof(AnyDirty));
        }

        private void SetContext(RecordContext ctx)
        {
            if (ctx == null) return;
            _context = ctx;
            OnPropertyChanged(nameof(LockText)); OnPropertyChanged(nameof(IsReadOnly));
            OnPropertyChanged(nameof(CanEditAssessment)); OnPropertyChanged(nameof(CanEditSeasons)); OnPropertyChanged(nameof(CanEditVisits)); OnPropertyChanged(nameof(CanEditTalents));
            SaveAssessmentCommand.NotifyCanExecuteChanged(); SaveSeasonsCommand.NotifyCanExecuteChanged();
            SaveVisitsCommand.NotifyCanExecuteChanged(); SaveTalentsCommand.NotifyCanExecuteChanged();
        }

        private T Read<T>(Func<T> read) where T : class
        {
            var r = Load(read, null);
            if (r == null && !HasError) Error(Strings.RecordNotFound);
            return r;
        }

        // ------------------------------------------------------------ assessment

        private void LoadAssessment()
        {
            if (!ShowAssessment) return;
            var sheet = Read(() => Svc.GetAssessment(T, _enrollmentId));
            if (sheet == null) return;
            _loading = true;
            SetContext(sheet.Context);
            _assessmentVersion = sheet.Version;
            bool editable = CanEditAssessment;
            Fill(Periods, sheet.Periods.Select(p => new PeriodHeader { Info = p }));
            var rows = new List<AssessmentRowItem>();
            int n = 0;
            foreach (var o in sheet.Subjects)
            {
                sheet.Remarks.TryGetValue(o.Id, out var remark);
                var row = new AssessmentRowItem(o, ++n, editable, remark, Changed);
                foreach (var p in sheet.Periods)
                {
                    var cell = sheet.Cells.FirstOrDefault(c => c.OfferingId == o.Id && c.PeriodId == p.Id);
                    bool cellEditable = row.Editable && !p.Retired;
                    row.Cells.Add(new AssessmentCellItem(o.Id, p.Id, LevelChoices, cell?.Level, cellEditable, o.Name + " — " + p.Name, Changed));
                }
                rows.Add(row);
            }
            Fill(Rows, rows);
            _behavior = sheet.Behavior ?? ""; _analysis = sheet.Analysis ?? "";
            OnPropertyChanged(nameof(Behavior)); OnPropertyChanged(nameof(Analysis));
            _assessmentKey = AssessmentKey();
            _loading = false;
            OnPropertyChanged(nameof(NoSubjects)); OnPropertyChanged(nameof(NoPeriods)); OnPropertyChanged(nameof(AssessmentVersionText));
            Changed();
        }

        private string AssessmentKey() =>
            string.Join(";", Rows.SelectMany(r => r.Cells).Select(c => c.Offering.ToString("N") + c.Period.ToString("N") + (int?)c.Level.Value))
            + "|" + string.Join(";", Rows.Select(r => r.Info.Id.ToString("N") + r.Remark)) + "|" + _behavior + "|" + _analysis;

        private void SaveAssessment()
        {
            var input = new AssessmentSheetInput { ExpectedVersion = _assessmentVersion, Behavior = _behavior, Analysis = _analysis };
            foreach (var row in Rows.Where(r => r.Editable))
            {
                foreach (var c in row.Cells.Where(c => c.Editable && c.Level.Value.HasValue))
                    input.Cells.Add(new AssessmentCell { OfferingId = c.Offering, PeriodId = c.Period, Level = c.Level.Value.Value });
                if (!string.IsNullOrWhiteSpace(row.Remark)) input.Remarks[row.Info.Id] = row.Remark;
            }
            if (Do(() => Svc.SaveAssessment(T, _enrollmentId, input)) != null) LoadAssessment();
        }

        // ------------------------------------------------------------ seasons

        private void LoadSeasons()
        {
            if (!ShowSeasons) return;
            var rec = Read(() => Svc.GetSeasons(T, _enrollmentId));
            if (rec == null) return;
            _loading = true;
            SetContext(rec.Context);
            _seasonVersion = rec.Version;
            bool editable = CanEditSeasons;
            Fill(Seasons, new[] { Season.Fall, Season.Winter, Season.Spring }.Select(s => new SeasonItem(s, SeasonStates, rec.Entries.FirstOrDefault(e => e.Season == s), editable, Changed)));
            _seasonKey = SeasonKey();
            _loading = false;
            Changed();
        }

        private string SeasonKey() => string.Join(";", Seasons.Select(s => s.State.Value + ":" + (s.State.Value == 1 ? s.Text : "")));

        private void SaveSeasons()
        {
            var input = new SeasonInput { ExpectedVersion = _seasonVersion };
            foreach (var s in Seasons)
            {
                if (s.State.Value == 2) input.Entries.Add(new SeasonEntry { Season = s.Season, NotApplicable = true });
                else if (s.State.Value == 1) input.Entries.Add(new SeasonEntry { Season = s.Season, Text = s.Text });
            }
            if (Do(() => Svc.SaveSeasons(T, _enrollmentId, input)) != null) LoadSeasons();
        }

        // ------------------------------------------------------------ visits

        private void LoadVisits()
        {
            if (!ShowVisits) return;
            var rec = Read(() => Svc.GetVisits(T, _enrollmentId));
            if (rec == null) return;
            _loading = true;
            SetContext(rec.Context);
            _visitVersion = rec.Version;
            _followUp = rec.FollowUp ?? ""; _visit = rec.Visit ?? "";
            OnPropertyChanged(nameof(FollowUp)); OnPropertyChanged(nameof(Visit));
            _visitKey = VisitKey();
            _loading = false;
            Changed();
        }

        private string VisitKey() => _followUp + "\u0001" + _visit;

        private void SaveVisits()
        {
            if (Do(() => Svc.SaveVisits(T, _enrollmentId, new VisitInput { ExpectedVersion = _visitVersion, FollowUp = _followUp, Visit = _visit })) != null) LoadVisits();
        }

        // ------------------------------------------------------------ talents

        private void LoadTalents()
        {
            if (!ShowTalents) return;
            var rec = Read(() => Svc.GetTalents(T, _enrollmentId));
            if (rec == null) return;
            _loading = true;
            SetContext(rec.Context);
            _talentVersion = rec.Version;
            bool editable = CanEditTalents;
            var cats = new List<TalentCategoryItem>();
            foreach (var k in rec.Catalog)
            {
                var item = new TalentCategoryItem { Info = k };
                foreach (var o in k.Options) item.Options.Add(new TalentOptionItem(o, rec.Selected.Contains(o.Id), editable, OptionChanged));
                cats.Add(item);
            }
            Fill(TalentCategories, cats);
            _talentCompleted = rec.Completed;
            OnPropertyChanged(nameof(TalentCompleted)); OnPropertyChanged(nameof(TalentNotStarted)); OnPropertyChanged(nameof(NoTalentCatalog));
            _talentKey = TalentKey();
            _loading = false;
            Changed();
        }

        /// <summary>Selecting an option marks the form completed (a completed form may also have no selection).</summary>
        private void OptionChanged()
        {
            if (_loading) return;
            if (!_talentCompleted && TalentCategories.SelectMany(k => k.Options).Any(o => o.Selected)) { _talentCompleted = true; OnPropertyChanged(nameof(TalentCompleted)); OnPropertyChanged(nameof(TalentNotStarted)); }
            Changed();
        }

        private string TalentKey() => _talentCompleted + "|" + string.Join(";", TalentCategories.SelectMany(k => k.Options).Where(o => o.Selected).Select(o => o.Info.Id.ToString("N")));

        private void SaveTalents()
        {
            var input = new TalentInput { ExpectedVersion = _talentVersion, Completed = _talentCompleted };
            input.Selected.AddRange(TalentCategories.SelectMany(k => k.Options).Where(o => o.Editable && o.Selected).Select(o => o.Info.Id));
            if (Do(() => Svc.SaveTalents(T, _enrollmentId, input)) != null) LoadTalents();
        }

        // ------------------------------------------------------------ navigation

        private void Back()
        {
            if (AnyDirty && !_leave.Confirm(this)) { Error(Strings.ConfirmLeaveUnsaved); return; }
            _workspace.ShowStudentList(_back);
        }

        public override void Clear()
        {
            Rows.Clear(); Periods.Clear(); Seasons.Clear(); TalentCategories.Clear();
            _behavior = _analysis = _followUp = _visit = "";
            base.Clear();
        }
    }
}
