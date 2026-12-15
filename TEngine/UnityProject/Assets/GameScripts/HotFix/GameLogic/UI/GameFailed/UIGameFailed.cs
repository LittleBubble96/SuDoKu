using System;
using Cysharp.Threading.Tasks;
using GameLogic.Localization;
using GameLogic.Sudoku;
using TEngine;
using TMPro;
using UnityEngine;

namespace GameLogic
{
    public sealed class GameFailedContext
    {
        public readonly SudokuGameController Game;
        public readonly int LevelRevision;
        public readonly int EmptyCells;

        public GameFailedContext(SudokuGameController game)
        {
            Game = game ?? throw new ArgumentNullException(nameof(game));
            LevelRevision = game.LevelRevision;
            // 与局内“已填”保持一致，填错的数字也占一格。
            if (game.Session.HasLevel)
                for (int i = 0; i < SudokuBoard.CellCount; i++)
                    if (game.Session.Value(i) == 0) EmptyCells++;
        }

        public bool IsCurrent => Game.LevelRevision == LevelRevision && Game.IsAwaitingRevive;
    }

    [Window(UILayer.Top, "UIGameFailed")]
    public sealed class UIGameFailed : UIWindow
    {
        private const string Dialog = "Panel/Dialog/";
        private const int NearFinishCells = 20;
        private GameFailedContext _context;
        private UIPopupAnimation _animation;
        private TMP_Text _title, _description, _restartLabel, _reviveLabel;
        private XYButton _restart, _revive, _close, _mask;
        private bool _busy, _adFailed;
        private static bool HasReviveAd => !string.IsNullOrWhiteSpace(AdIds.Revive);

        protected override void ScriptGenerator()
        {
            base.ScriptGenerator();
            _animation = new UIPopupAnimation(gameObject.GetComponent<CanvasGroup>(),
                FindChildComponent<RectTransform>("Panel/Dialog"));
            _title = FindChildComponent<TMP_Text>(Dialog + "m_title");
            _description = FindChildComponent<TMP_Text>(Dialog + "m_des");
            _description.enableWordWrapping = true;
            _restartLabel = FindChildComponent<TMP_Text>(Dialog + "ReplayBtn/m_text");
            _reviveLabel = FindChildComponent<TMP_Text>(Dialog + "AdReceiveBtn/m_text");
            _restart = CreateWidget<XYButton>(Dialog + "ReplayBtn");
            _revive = CreateWidget<XYButton>(Dialog + "AdReceiveBtn");
            _close = CreateWidget<XYButton>(Dialog + "CloseBtn");
            _mask = CreateWidget<XYButton>("Panel/Close_Btn");
            _restart.OnAddListener(Restart);
            _close.OnAddListener(Restart);
            _mask.OnAddListener(Restart);
            _revive.OnAddListener(() => ReviveAsync().Forget());

            Theme(Dialog + "Bg", SudokuThemeRole.Surface);
            Theme(Dialog + "CloseBtn/icon", SudokuThemeRole.MutedText);
            Theme(Dialog + "ReplayBtn/bg", SudokuThemeRole.Accent);
            Theme(Dialog + "AdReceiveBtn/bg", SudokuThemeRole.Accent);
            Theme(Dialog + "AdReceiveBtn/icon", SudokuThemeRole.Surface);
            UIThemeColor.Bind(_title, SudokuThemeRole.Text);
            UIThemeColor.Bind(_description, SudokuThemeRole.MutedText);
            UIThemeColor.Bind(_restartLabel, SudokuThemeRole.Accent);
            UIThemeColor.Bind(_reviveLabel, SudokuThemeRole.Surface);
            foreach (var text in new[] { _title, _description, _restartLabel, _reviveLabel })
            {
                text.raycastTarget = false;
                text.fontSizeMax = text.fontSize;
                text.fontSizeMin = text.fontSize * .5f;
                text.enableAutoSizing = true;
            }
        }

        protected override void RegisterEvent()
        {
            base.RegisterEvent();
            AddUIEvent(EventDefine.SudokuStateChanged, RefreshDisplay);
            AddUIEvent(LocalizationModule.Event_LanguageChanged, RefreshDisplay);
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            AdSystem.StateChanged += OnAdStateChanged;
        }

        protected override void OnRefresh()
        {
            base.OnRefresh();
            _context = UserData as GameFailedContext;
            _busy = _adFailed = false;
            if (HasReviveAd) AdSystem.EnterPage(AdIds.Revive);
            RefreshDisplay();
        }

        private void RefreshDisplay()
        {
            if (_context == null) return;
            _title.text = LocalizationHelper.GetLocalText(LanguageKey.game_failed_title);
            _restartLabel.text = LocalizationHelper.GetLocalText(LanguageKey.game_failed_restart);
            _reviveLabel.text = LocalizationHelper.GetLocalText(LanguageKey.game_failed_revive);
            var state = HasReviveAd ? AdSystem.GetState(AdIds.Revive) : RewardedAdState.Idle;
            string descriptionKey = _adFailed ? LanguageKey.game_failed_ad_failed :
                state == RewardedAdState.Loading ? LanguageKey.reward_ad_loading :
                state == RewardedAdState.Failed ? LanguageKey.reward_ad_retry : LanguageKey.game_failed_revive_desc;
            string description = LocalizationHelper.GetLocalText(descriptionKey);
            if (descriptionKey == LanguageKey.game_failed_revive_desc &&
                _context.EmptyCells > 0 && _context.EmptyCells <= NearFinishCells)
            {
                string remaining = LocalizationHelper.GetLocalText(LanguageKey.game_failed_remaining);
                description = string.Format(remaining, _context.EmptyCells) + "\n" + description;
            }
            _description.text = description;
            bool canAct = !_busy && !_context.Game.IsAdShowing && _context.IsCurrent;
            _restart.Interactable = _close.Interactable = _mask.Interactable = canAct;
            _revive.Interactable = canAct && HasReviveAd &&
                state != RewardedAdState.Loading && state != RewardedAdState.Showing;
        }

        private void Restart()
        {
            if (_busy || IsAnimating || _context?.IsCurrent != true) return;
            _busy = true;
            _context.Game.Restart();
            GameModule.UI.HideUI<UIGameFailed>();
        }

        private async UniTaskVoid ReviveAsync()
        {
            if (_busy || IsAnimating || !HasReviveAd || _context?.IsCurrent != true) return;
            if (!AdSystem.IsAdAvailable(AdIds.Revive))
            {
                _adFailed = false;
                AdSystem.Preload(AdIds.Revive);
                RefreshDisplay();
                return;
            }
            _busy = true; _adFailed = false;
            int version = OpenVersion;
            var context = _context;
            context.Game.SetAdShowing(true);
            RefreshDisplay();
            try
            {
                bool rewarded = await AdSystem.ShowRewardedAdAsync(AdIds.Revive);
                if (!IsOpen || OpenVersion != version || !context.IsCurrent) return;
                if (rewarded)
                {
                    if (context.Game.TryRevive(context.LevelRevision)) GameModule.UI.HideUI<UIGameFailed>();
                }
                else _adFailed = true;
            }
            catch (Exception error) { Debug.LogException(error); _adFailed = true; }
            finally
            {
                context.Game.SetAdShowing(false);
                if (IsOpen && OpenVersion == version) { _busy = false; RefreshDisplay(); }
            }
        }

        private void OnAdStateChanged(string id)
        {
            if (IsOpen && HasReviveAd && id == AdIds.Revive) RefreshDisplay();
        }
        protected override void OnUpdate()
        {
            if (!_busy && !IsAnimating && _context?.IsCurrent != true)
                GameModule.UI.CloseUI<UIGameFailed>();
        }
        protected override void OnInAnimation() => _animation.PlayIn(CompleteInAnimation);
        protected override void OnOutAnimation() => _animation.PlayOut(CompleteOutAnimation);
        protected override void OnClose()
        {
            _animation.Reset();
            if (HasReviveAd) AdSystem.ExitPage(AdIds.Revive);
            base.OnClose();
        }
        protected override void OnDestroy()
        {
            _animation.Reset();
            AdSystem.StateChanged -= OnAdStateChanged;
            base.OnDestroy();
        }
        private void Theme(string path, SudokuThemeRole role) =>
            UIThemeColor.Bind(FindChildComponent<UnityEngine.UI.Image>(path), role);
    }
}
