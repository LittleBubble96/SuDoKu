using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using GameLogic.Localization;
using GameLogic.Sudoku;
using TEngine;
using TMPro;
using UnityEngine;

namespace GameLogic
{
    [Window(UILayer.UI, "UIHome", fullScreen: true)]
    public sealed class UIHome : UIWindow
    {
        private static readonly string[] TabNames = { "Home", "DailyChallenge", "Statistics", "Setting" };
        private static readonly string[] TabKeys =
        {
            LanguageKey.home_title, LanguageKey.daily_challenge,
            LanguageKey.home_statistics, LanguageKey.home_setting
        };
        private static readonly string[] ContentLocations = { "UIHome_Home", "UIHome_DC", "UIHome_Statistics", "UIHome_Setting" };
        private readonly UIThemeColor[] _tabIcons = new UIThemeColor[4];
        private readonly UIThemeColor[] _tabColors = new UIThemeColor[4];
        private readonly TMP_Text[] _tabLabels = new TMP_Text[4];
        private Transform _content;
        private UIHomeHomeWidget _home;
        private UIHomeDailyWidget _daily;
        private UIHomeSettingWidget _settings;
        private UIHomeStatisticsWidget _statistics;
        private DateTime? _pendingDailyDate;
        private readonly int[] _loadingVersion = new int[TabNames.Length];
        private CanvasGroup _contentInput;
        private Exception _loadError;
        public int SelectedTab { get; private set; }
        private int ContentIndex => SelectedTab;
        public bool IsContentReady => ContentIndex == 1 ? _daily != null : ContentIndex == 2 ? _statistics != null : ContentIndex == 3 ? _settings != null : _home != null;
        public UIHomeDailyWidget DailyPage => _daily;
        public UIHomeStatisticsWidget StatisticsPage => _statistics;

        protected override void ScriptGenerator()
        {
            base.ScriptGenerator();
            _content = FindChild("Panel/Content");
            if (!_content.TryGetComponent(out _contentInput))
                _contentInput = _content.gameObject.AddComponent<CanvasGroup>();
            var background = gameObject.GetComponent<UnityEngine.UI.Image>();
            UIThemeColor.Bind(background, SudokuThemeRole.Background);
            for (int i = 0; i < TabNames.Length; i++)
            {
                int tab = i;
                string path = "Panel/Bottom/Layout/" + TabNames[i];
                CreateWidget<XYButton>(path + "/root").OnAddListener(() => { if (tab == 1) GameSDK.BiManager.HomeEntryClick.SetData("daily_challenge").Report(); SelectTab(tab); });
                _tabIcons[i] = UIThemeColor.Bind(FindChildComponent<UnityEngine.UI.Image>(path + "/root/icon"), SudokuThemeRole.MutedText);
                _tabLabels[i] = FindChildComponent<TMP_Text>(path + "/root/m_text");
                _tabColors[i] = UIThemeColor.Bind(_tabLabels[i], SudokuThemeRole.MutedText);
            }
        }

        protected override void RegisterEvent()
        {
            base.RegisterEvent();
            AddUIEvent(LocalizationModule.Event_LanguageChanged, RefreshLabels);
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            // 如预制体内已放置页面实例，直接绑定并复用。
            for (int i = 0; i < _content.childCount; i++)
            {
                var child = _content.GetChild(i);
                if (child.name == "UIHome_DC") _daily = CreateWidget<UIHomeDailyWidget>(child.gameObject, false);
                else if (child.name == "UIHome_Statistics") _statistics = CreateWidget<UIHomeStatisticsWidget>(child.gameObject, false);
                else if (child.name == "UIHome_Setting") _settings = CreateWidget<UIHomeSettingWidget>(child.gameObject, false);
                else if (child.name == "UIHome_Home") _home = CreateWidget<UIHomeHomeWidget>(child.gameObject, false);
            }
        }

        protected override void OnRefresh()
        {
            base.OnRefresh();
            SudokuPresenter.Current.SetWindowActive(false);
            SudokuPresenter.Coins.RefreshView();
            RefreshLabels();
            ShowTab(SelectedTab);
            AutoShowSignInAsync(CloseToken).Forget();
        }

        protected override void OnClose()
        {
            _pendingDailyDate = null;
            GameModule.UI.CloseUI<UIDailySignIn>();
            GameModule.UI.CloseUI<UIDailyTask>();
            GameModule.UI.CloseUI<UIPalette>();
            base.OnClose();
        }

        private async UniTaskVoid AutoShowSignInAsync(CancellationToken token)
        {
            try
            {
                await WaitForContentAsync(token);
                await UniTask.WaitUntil(() => !SudokuPresenter.IsNavigating && !UIInteractionLock.IsLocked,
                    cancellationToken: token);
                if (!SudokuPresenter.DailySignIn.ClaimedToday)
                    await SudokuPresenter.ShowDailySignInAsync(this);
            }
            catch (OperationCanceledException) { }
        }

        public void SelectTab(int index)
        {
            if (index < 0 || index >= TabNames.Length || !IsOpen) return;
            if (index == SelectedTab && !_pendingDailyDate.HasValue && _loadError == null &&
                (IsContentReady || _loadingVersion[index] == OpenVersion)) return;
            ShowTab(index);
        }

        private void ShowTab(int index)
        {
            if (index != 1) _pendingDailyDate = null;
            SelectedTab = index;
            _loadError = null;
            for (int i = 0; i < TabNames.Length; i++)
            {
                var role = i == index ? SudokuThemeRole.Accent : SudokuThemeRole.MutedText;
                _tabIcons[i].SetRole(role);
                _tabColors[i].SetRole(role);
            }
            if (IsContentReady) RefreshContent();
            else
            {
                _contentInput.blocksRaycasts = false;
                LoadContentAsync(CloseToken).Forget();
            }
        }

        public void SelectDailyDate(DateTime date)
        {
            _pendingDailyDate = date.Date;
            SelectTab(1);
        }

        private void RefreshContent()
        {
            _contentInput.blocksRaycasts = true;
            SetVisible(_home, SelectedTab == 0);
            SetVisible(_daily, SelectedTab == 1);
            SetVisible(_statistics, SelectedTab == 2);
            SetVisible(_settings, SelectedTab == 3);
            switch (SelectedTab)
            {
                case 0: _home.RefreshDisplay(); break;
                case 1:
                    _daily.RefreshDisplayForDate(_pendingDailyDate);
                    _pendingDailyDate = null;
                    break;
                case 2: _statistics.RefreshDisplay(); break;
                case 3: _settings.RefreshDisplay(); break;
            }
        }

        private static void SetVisible(UIWidget page, bool visible)
        {
            if (page != null && page.Visible != visible) page.Visible = visible;
        }

        private void RefreshLabels()
        {
            for (int i = 0; i < TabKeys.Length; i++) _tabLabels[i].text = LocalizationHelper.GetLocalText(TabKeys[i]);
        }

        private async UniTaskVoid LoadContentAsync(CancellationToken token)
        {
            int page = ContentIndex;
            int openVersion = OpenVersion;
            if (_loadingVersion[page] == openVersion) return;
            _loadingVersion[page] = openVersion;
            GameObject instance = null;
            try
            {
                instance = await GameModule.Resource.LoadGameObjectAsync(ContentLocations[page], _content, token);
                token.ThrowIfCancellationRequested();
                if (!IsOpen || openVersion != OpenVersion || page != SelectedTab) return;
                if (instance == null) throw new InvalidOperationException("首页内容预制体加载失败。");
                instance.name = ContentLocations[page];
                if (page == 1) _daily = CreateWidget<UIHomeDailyWidget>(instance);
                else if (page == 2) _statistics = CreateWidget<UIHomeStatisticsWidget>(instance);
                else if (page == 3) _settings = CreateWidget<UIHomeSettingWidget>(instance);
                else _home = CreateWidget<UIHomeHomeWidget>(instance);
                instance = null; // 由窗口和 Widget 生命周期持有。
                RefreshContent();
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (openVersion == OpenVersion && page == SelectedTab)
                {
                    _loadError = error;
                    _contentInput.blocksRaycasts = true;
                }
                Debug.LogException(error);
            }
            finally
            {
                if (instance != null)
                {
                    instance.SetActive(false);
                    UnityEngine.Object.Destroy(instance);
                }
                if (_loadingVersion[page] == openVersion) _loadingVersion[page] = 0;
            }
        }

        public async UniTask WaitForContentAsync(CancellationToken token)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(token, CloseToken))
                await UniTask.WaitUntil(() => IsContentReady || _loadError != null, cancellationToken: linked.Token);
            if (_loadError != null) throw _loadError;
        }
    }
}
