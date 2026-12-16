using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using GameLogic.Localization;
using GameLogic.Sudoku;
using TEngine;
using TMPro;
using UnityEngine;

namespace GameLogic
{
    public sealed class UIHomeDailyWidget : UIWidget
    {
        private const int CalendarDays = 42;
        private const string Calendar = "Center/Layout/Content/Panel/Calendar/";
        private const string Panel = "Center/Layout/Content/Panel/";
        private const string Bottom = "Center/Layout/Bottom/Panel/";
        private const string Top = "Center/Layout/Top/";
        private static readonly string[] Weekdays =
        {
            LanguageKey.daily_weekday_monday, LanguageKey.daily_weekday_tuesday, LanguageKey.daily_weekday_wednesday,
            LanguageKey.daily_weekday_thursday, LanguageKey.daily_weekday_friday, LanguageKey.daily_weekday_saturday, LanguageKey.daily_weekday_sunday
        };
        private readonly TMP_Text[] _weekdayLabels = new TMP_Text[Weekdays.Length];
        private readonly List<DailyCalendarItem> _days = new List<DailyCalendarItem>(CalendarDays);
        private XYButton _previous, _next, _start;
        private TMP_Text _month, _info, _status, _startLabel, _monthProgress;
        private UnityEngine.UI.Image _monthFill;
        private GameObject _statusDot, _trophyLock;
        private UnityEngine.UI.Image _trophyIcon;
        private Sprite _sprite;
        private string _requestedIcon;
        private int _iconVersion;
        private DateTime _lastToday;
        private bool _opening, _openingTrophies;
        public DateTime SelectedDate { get; private set; }
        public DateTime ViewedMonth { get; private set; }

        private TMP_Text _title, _trophyGalleryLabel, _trophyDescription, _trophyUnlockDescription, _trophyName;

        protected override void ScriptGenerator()
        {
            base.ScriptGenerator();
            _title = FindChildComponent<TMP_Text>("Top/Center/m_title");
            _trophyGalleryLabel = FindChildComponent<TMP_Text>("Top/Trophy/Btn/m_text");
            _trophyDescription = FindChildComponent<TMP_Text>(Top + "m_des1");
            _trophyUnlockDescription = FindChildComponent<TMP_Text>(Top + "m_des2");
            _trophyName = FindChildComponent<TMP_Text>(Top + "m_title");
            _trophyIcon = FindChildComponent<UnityEngine.UI.Image>(Top + "Trophy/icon");
            _trophyIcon.enabled = false;
            _trophyLock = FindChild(Top + "Trophy/LockBg").gameObject;
            _previous = CreateWidget<XYButton>(Panel + "Left/Btn");
            _next = CreateWidget<XYButton>(Panel + "Right/Btn");
            _previous.OnAddListener(() => MoveMonth(-1));
            _next.OnAddListener(() => MoveMonth(1));
            _start = CreateWidget<XYButton>(Bottom + "ContinueGameBtn");
            _start.OnAddListener(() => StartAsync().Forget());
            CreateWidget<XYButton>("Top/Back/Btn").OnAddListener(() => (OwnerWindow as UIHome)?.SelectTab(0));
            CreateWidget<XYButton>("Top/Trophy/Btn").OnAddListener(() => OpenTrophiesAsync().Forget());
            _month = FindChildComponent<TMP_Text>(Panel + "m_title");
            _info = FindChildComponent<TMP_Text>(Bottom + "m_title");
            _status = FindChildComponent<TMP_Text>(Bottom + "m_des");
            _startLabel = FindChildComponent<TMP_Text>(Bottom + "ContinueGameBtn/m_text");
            _monthProgress = FindChildComponent<TMP_Text>(Top + "Progress/m_progress");
            _monthFill = FindChildComponent<UnityEngine.UI.Image>(Top + "Progress/ProgressFill");
            _statusDot = FindChild(Bottom + "bubble").gameObject;
            _monthFill.type = UnityEngine.UI.Image.Type.Filled;
            _monthFill.fillMethod = UnityEngine.UI.Image.FillMethod.Horizontal;
            BindThemes();
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            var today = SudokuPresenter.Current.Today;
            SelectedDate = today < SudokuDailyRules.FirstDate ? SudokuDailyRules.FirstDate : today;
            ViewedMonth = SudokuDailyRules.Month(SelectedDate);
            var template = FindChild(Calendar + "Layout/CalendarItem1");
            template.gameObject.SetActive(false);
            var grid = template.parent.GetComponent<UnityEngine.UI.GridLayoutGroup>();
            if (grid != null) { grid.constraint = UnityEngine.UI.GridLayoutGroup.Constraint.FixedColumnCount; grid.constraintCount = 7; }
            for (int i = 0; i < CalendarDays; i++)
            {
                var item = CreateWidgetByPrefab<DailyCalendarItem>(template.gameObject, template.parent);
                item.gameObject.name = "CalendarDay" + i;
                _days.Add(item);
            }
        }

        protected override void RegisterEvent()
        {
            base.RegisterEvent();
            AddUIEvent(EventDefine.SudokuStateChanged, RefreshDisplay);
            AddUIEvent(EventDefine.SudokuTrophiesChanged, RefreshDisplay);
            AddUIEvent(LocalizationModule.Event_LanguageChanged, RefreshDisplay);
        }

        public void SelectDate(DateTime date)
        {
            var game = SudokuPresenter.Current;
            if (!SudokuDailyRules.CanStart(date, game.Today)) return;
            if (_lastToday != game.Today || ViewedMonth != SudokuDailyRules.Month(date))
            {
                RefreshDisplayForDate(date);
                return;
            }
            if (date.Date == SelectedDate) return;
            var previous = SelectedDate;
            SelectedDate = date.Date;
            int offset = SudokuDailyRules.MondayOffset(ViewedMonth);
            _days[offset + previous.Day - 1].Refresh(previous, true, _lastToday, SelectedDate, game.GetDaily(previous), SelectDate);
            _days[offset + SelectedDate.Day - 1].Refresh(SelectedDate, true, _lastToday, SelectedDate, game.GetDaily(SelectedDate), SelectDate);
            RefreshDetails(game);
        }

        internal void RefreshDisplayForDate(DateTime? date)
        {
            if (date.HasValue && SudokuDailyRules.CanStart(date.Value, SudokuPresenter.Current.Today))
            {
                SelectedDate = date.Value.Date;
                ViewedMonth = SudokuDailyRules.Month(SelectedDate);
            }
            RefreshDisplay();
        }

        public void MoveMonth(int direction)
        {
            if (direction != -1 && direction != 1) return;
            var today = SudokuPresenter.Current.Today;
            if (direction < 0 && ViewedMonth <= SudokuDailyRules.FirstDate || direction > 0 && ViewedMonth >= SudokuDailyRules.Month(today)) return;
            ViewedMonth = ViewedMonth.AddMonths(direction);
            SelectedDate = ViewedMonth.AddDays(Math.Min(SelectedDate.Day, DateTime.DaysInMonth(ViewedMonth.Year, ViewedMonth.Month)) - 1);
            if (SelectedDate > today) SelectedDate = today;
            RefreshDisplay();
        }

        public void RefreshDisplay()
        {
            if (!Visible) return;
            var game = SudokuPresenter.Current;
            if (game == null || _days.Count != CalendarDays) return;
            _lastToday = game.Today;
            game.RefreshDailyCalendar();
            _month.text = string.Format(LocalizationHelper.GetLocalText(LanguageKey.daily_calendar_month), ViewedMonth.Year, ViewedMonth.Month);
            for (int i = 0; i < _weekdayLabels.Length; i++)
                _weekdayLabels[i].text = LocalizationHelper.GetLocalText(Weekdays[i]);
            int offset = SudokuDailyRules.MondayOffset(ViewedMonth);
            var first = ViewedMonth.AddDays(-offset);
            for (int i = 0; i < CalendarDays; i++)
            {
                var date = first.AddDays(i);
                _days[i].Refresh(date, date.Month == ViewedMonth.Month && date.Year == ViewedMonth.Year, _lastToday, SelectedDate, game.GetDaily(date), SelectDate);
            }
            RefreshDetails(game);
            RefreshMonth(game);
        }

        private void RefreshDetails(SudokuGameController game)
        {
            var record = game.GetDaily(SelectedDate);
            bool completed = record?.completed == true;
            _info.text = string.Format(LocalizationHelper.GetLocalText(LanguageKey.daily_selected_date),
                SelectedDate.Month, SelectedDate.Day);
            _status.text = completed ? LocalizationHelper.GetLocalText(LanguageKey.sudoku_ui_complete) : record == null ? "0%" :
                string.Format(LocalizationHelper.GetLocalText(LanguageKey.daily_progress), record.progressPercent);
            _statusDot.SetActive(record != null);
            string startKey = LanguageKey.challenge_btn;
            if (completed) startKey = LanguageKey.sudoku_ui_complete;
            else if (record != null)
                startKey = SelectedDate == _lastToday ? LanguageKey.daily_continue_today : LanguageKey.continue_btn;
            _startLabel.text = LocalizationHelper.GetLocalText(startKey);
            _start.Interactable = !_opening && game.CanOpenDaily(SelectedDate);
        }

        private void RefreshMonth(SudokuGameController game)
        {
            _previous.Interactable = ViewedMonth > SudokuDailyRules.FirstDate;
            _next.Interactable = ViewedMonth < SudokuDailyRules.Month(_lastToday);
            var trophy = game.Trophies.GetForMonth(ViewedMonth.Year, ViewedMonth.Month);
            int wins = trophy?.CompletedDays ?? game.CompletedDays(ViewedMonth);
            int days = trophy?.RequiredDays ?? DateTime.DaysInMonth(ViewedMonth.Year, ViewedMonth.Month);
            _monthProgress.text = wins + "/" + days;
            _monthFill.fillAmount = Mathf.Clamp01(wins / (float)days);
            _title.text = LocalizationHelper.GetLocalText(LanguageKey.daily_challenge);
            _trophyGalleryLabel.text = LocalizationHelper.GetLocalText(LanguageKey.daily_trophy_hall);
            _trophyDescription.text = LocalizationHelper.GetLocalText(LanguageKey.daily_monthly_trophy);
            _trophyUnlockDescription.text = trophy == null ? "" : LocalizationHelper.GetLocalText(trophy.Config.DescriptionKey);
            _trophyName.text = trophy == null ? "" : LocalizationHelper.GetLocalText(trophy.Config.NameKey);
            _trophyLock.SetActive(trophy != null && !trophy.IsObtained);
            if (_requestedIcon != trophy?.Icon)
            {
                _requestedIcon = trophy?.Icon;
                _trophyIcon.enabled = false;
                int version = ++_iconVersion;
                if (_requestedIcon != null) LoadIconAsync(_requestedIcon, version).Forget();
            }
        }

        private async UniTaskVoid LoadIconAsync(string location, int version)
        {
            Sprite asset = null;
            try
            {
                asset = await GameModule.Resource.LoadAssetAsync<Sprite>(location, gameObject.GetCancellationTokenOnDestroy());
                if (version != _iconVersion) return;
                if (asset == null) throw new InvalidOperationException("奖杯图标加载失败: " + location);
                if (_sprite != null) GameModule.Resource.UnloadAsset(_sprite);
                _sprite = asset;
                asset = null;
                _trophyIcon.sprite = _sprite;
                _trophyIcon.enabled = true;
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (version == _iconVersion) _requestedIcon = null;
                Debug.LogException(error);
            }
            finally
            {
                if (asset != null) GameModule.Resource.UnloadAsset(asset);
            }
        }

        protected override void OnDestroy()
        {
            _iconVersion++;
            if (_sprite != null) GameModule.Resource.UnloadAsset(_sprite);
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            if (!Visible || !OwnerWindow.IsOpen || SudokuPresenter.Current == null) return;
            var today = SudokuPresenter.Current.Today;
            if (today == _lastToday) return;
            if (SelectedDate == _lastToday && today >= SudokuDailyRules.FirstDate) { SelectedDate = today; ViewedMonth = SudokuDailyRules.Month(today); }
            RefreshDisplay();
        }

        private async UniTaskVoid StartAsync()
        {
            if (_opening || SudokuPresenter.IsNavigating) return;
            _opening = true;
            _start.Interactable = false;
            try { await SudokuPresenter.StartDailyChallengeAsync(SelectedDate); }
            catch (Exception error) { Debug.LogException(error); }
            finally { _opening = false; if (OwnerWindow.IsOpen && Visible) RefreshDetails(SudokuPresenter.Current); }
        }

        private async UniTaskVoid OpenTrophiesAsync()
        {
            if (_openingTrophies || SudokuPresenter.IsNavigating) return;
            _openingTrophies = true; int version = OwnerWindow.OpenVersion;
            try
            {
                var gallery = await GameModule.UI.ShowUIAsyncAwait<UITrophyGallery>(new UITrophyGallery.Context(SudokuPresenter.Current, ViewedMonth.Year));
                if (!OwnerWindow.IsOpen || OwnerWindow.OpenVersion != version) GameModule.UI.CloseUI<UITrophyGallery>();
                else if (gallery != null) await gallery.WaitForContentAsync(OwnerWindow.gameObject.GetCancellationTokenOnDestroy());
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { Debug.LogException(error); }
            finally { _openingTrophies = false; }
        }

        private void Theme(string path, SudokuThemeRole role)
        {
            var graphic = FindChild(path).GetComponent<UnityEngine.UI.Graphic>();
            if (graphic != null) UIThemeColor.Bind(graphic, role);
        }

        private void BindThemes()
        {
            UIThemeColor.Bind(_month, SudokuThemeRole.Text);
            UIThemeColor.Bind(_info, SudokuThemeRole.Text);
            UIThemeColor.Bind(_status, SudokuThemeRole.MutedText);
            UIThemeColor.Bind(_startLabel, SudokuThemeRole.Surface);
            UIThemeColor.Bind(_monthProgress, SudokuThemeRole.MutedText);
            UIThemeColor.Bind(_monthFill, SudokuThemeRole.Accent);
            Theme(Top + "Progress/ProgressBg", SudokuThemeRole.Matching);
            Theme(Bottom + "ContinueGameBtn/bg", SudokuThemeRole.Accent);
            Theme(Bottom + "bubble", SudokuThemeRole.Accent);
            Theme(Panel + "Left/Btn/icon", SudokuThemeRole.Text);
            Theme(Panel + "Right/Btn/icon", SudokuThemeRole.Text);
            Theme("Top/Back/Btn/icon", SudokuThemeRole.Text);
            UIThemeColor.Bind(_title, SudokuThemeRole.Text);
            Theme("Top/Trophy/Btn/icon", SudokuThemeRole.Accent);
            UIThemeColor.Bind(_trophyGalleryLabel, SudokuThemeRole.Accent);
            UIThemeColor.Bind(_trophyName, SudokuThemeRole.Text);
            UIThemeColor.Bind(_trophyDescription, SudokuThemeRole.MutedText);
            UIThemeColor.Bind(_trophyUnlockDescription, SudokuThemeRole.MutedText);
            for (int i = 0; i < _weekdayLabels.Length; i++)
            {
                var label = FindChildComponent<TMP_Text>(Calendar + "m_" + (i + 1));
                _weekdayLabels[i] = label;
                UIThemeColor.Bind(label, SudokuThemeRole.MutedText);
            }
        }
    }
}
