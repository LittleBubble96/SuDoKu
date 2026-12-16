using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using GameLogic.Sudoku;
using GameLogic.Localization;
using TEngine;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace GameLogic
{
    [Window(UILayer.UI, "UISudoku", fullScreen: true)]
    public sealed class UISudoku : UIWindow
    {
        private const string LayoutPath = "Panel/Layout/";
        private const float ToastMoveDistance = 100f;
        private const float ToastInDuration = .18f;
        private const float ToastHoldDuration = 2f;
        private const float ToastOutDuration = .18f;
        private SudokuGameController _game;
        private SudokuBoardWidget _board;
        private RectTransform _boardRect;
        private RectTransform _layoutRect;
        private VerticalLayoutGroup _verticalLayoutGroup;
        private SudokuHintWidget _hint;
        private SudokuAllNotesWidget _allNotes;
        private RectTransform _toastRect;
        private CanvasGroup _toastCanvas;
        private TMP_Text _toastText;
        private Vector2 _toastPosition;
        private Sequence _toastSequence;
        private XYButton _undo, _clear, _notes, _pause;
        private TMP_Text _level, _progress, _time, _noteState, _error;
        private UIThemeColor _noteStateColor;
        private UnityEngine.UI.Image _pauseIcon;
        private Sprite _pauseSprite, _playSprite;
        private bool _loadingPlayIcon, _destroyed;
        private readonly int[] _remaining = new int[10];
        private bool _canEdit;
        private readonly List<SudokuNumberWidget> _numbers = new List<SudokuNumberWidget>(9);
        private long _displaySecond = -1;
        private bool _bannerRequested;
        private bool _bannerUnlocked;
        private bool _openingSettings;
        private bool _openingSettlement;
        private bool _openingGameFailed;
        private string _shownSettlement;

        private float _retrySettlementAt;
        private float _retryGameFailedAt;
        public bool IsBoardReady => _board?.IsReady == true;
        public SudokuSession Session => _game?.Session;
        private TMP_Text _undoLabel, _clearLabel, _notesLabel, _hintLabel;

        protected override void ScriptGenerator()
        {
            base.ScriptGenerator();
            _undoLabel = FindChildComponent<TMP_Text>(LayoutPath + "PropArea/UnDoBtn/m_text");
            _clearLabel = FindChildComponent<TMP_Text>(LayoutPath + "PropArea/ClearBtn/m_text");
            _notesLabel = FindChildComponent<TMP_Text>(LayoutPath + "PropArea/NoteBtn/m_text");
            _hintLabel = FindChildComponent<TMP_Text>(LayoutPath + "PropArea/TipsBtn/m_text");
            _level = FindChildComponent<TMP_Text>(LayoutPath + "Board/SudoInfoPanel/Level");
            _progress = FindChildComponent<TMP_Text>(LayoutPath + "Board/SudoInfoPanel/Progress");
            _error = FindChildComponent<TMP_Text>(LayoutPath + "Board/SudoInfoPanel/error");
            _time = FindChildComponent<TMP_Text>(LayoutPath + "Board/SudoInfoPanel/m_time");
            _noteState = FindChildComponent<TMP_Text>(LayoutPath + "PropArea/NoteBtn/Toggle/m_text");
            _boardRect = FindChildComponent<RectTransform>(LayoutPath + "Board");
            _noteStateColor = _noteState.GetComponent<UIThemeColor>();
            _pauseIcon = FindChildComponent<UnityEngine.UI.Image>(LayoutPath + "Top/StopBtn/Icon");
            _layoutRect = FindChildComponent<RectTransform>(LayoutPath);
            _verticalLayoutGroup = _layoutRect.GetComponent<VerticalLayoutGroup>();
            _toastRect = FindChildComponent<RectTransform>(LayoutPath + "Board/Toast");
            _toastCanvas = _toastRect.GetComponent<CanvasGroup>();
            _toastText = FindChildComponent<TMP_Text>(LayoutPath + "Board/Toast/m_des");
            _toastPosition = _toastRect.anchoredPosition;
            _toastCanvas.interactable = false;
            _toastCanvas.blocksRaycasts = false;
            _toastText.raycastTarget = false;
            _toastText.enableWordWrapping = true;
            _toastText.fontSizeMax = _toastText.fontSize;
            _toastText.fontSizeMin = _toastText.fontSize * .5f;
            _toastText.enableAutoSizing = true;
            UIThemeColor.Bind(_toastRect.GetComponent<UnityEngine.UI.Image>(), SudokuThemeRole.Related);
            UIThemeColor.Bind(_toastText, SudokuThemeRole.Text);
            ResetToast();
            _pauseIcon.preserveAspect = true;
            _pauseSprite = _pauseIcon.sprite;
            UIThemeColor.Bind(_pauseIcon, SudokuThemeRole.Text);
            _board = CreateWidget<SudokuBoardWidget>(LayoutPath + "Board/m_rect_Board");
            _hint = CreateWidget<SudokuHintWidget>(LayoutPath + "PropArea/TipsBtn");
            _allNotes = CreateWidget<SudokuAllNotesWidget>(LayoutPath + "PropArea/AllNoteBtn");
            _undo = CreateWidget<XYButton>(LayoutPath + "PropArea/UnDoBtn");
            _clear = CreateWidget<XYButton>(LayoutPath + "PropArea/ClearBtn");
            _notes = CreateWidget<XYButton>(LayoutPath + "PropArea/NoteBtn");
            _pause = CreateWidget<XYButton>(LayoutPath + "Top/StopBtn");
            var back = CreateWidget<XYButton>(LayoutPath + "Top/BackBtn");
            var palette = CreateWidget<XYButton>(LayoutPath + "Top/ColorBtn");
            var settings = CreateWidget<XYButton>(LayoutPath + "Top/SettingBtn");
            _undo.OnAddListener(() => _game.Undo());
            _clear.OnAddListener(() => EnterDigit(0));
            _notes.OnAddListener(() => _game.ToggleNotes());
            _pause.OnAddListener(() => _game.TogglePause());
            back.OnAddListener(() => RequestPopup(EventDefine.SudokuBackRequested));
            palette.OnAddListener(() => SudokuPresenter.ShowPaletteAsync(this).Forget());
            settings.OnAddListener(() => OpenSettingsAsync().Forget());
        }
        protected override void RegisterEvent()
        {
            base.RegisterEvent();
            AddUIEvent(EventDefine.SudokuStateChanged, RefreshState);
            AddUIEvent(EventDefine.SudokuSelectionChanged, RefreshSelection);
            AddUIEvent(EventDefine.SudokuNoteModeChanged, RefreshNoteMode);
            AddUIEvent<int>(EventDefine.SudokuCellNotesChanged, RefreshCellNotes);
            AddUIEvent(LocalizationModule.Event_LanguageChanged, RefreshLanguage);
        }
        protected override void OnCreate()
        {
            base.OnCreate();
            _game = (UserData as SudokuContext)?.Game ?? throw new InvalidOperationException("缺少数独游戏数据。");
            var template = FindChild(LayoutPath + "Bottom/Layout/Num1");
            var objects = new GameObject[9]; objects[0] = template.gameObject;
            // 先复制未绑定事件的 Num1，保留你配置的父布局、间距和尺寸。
            for (int i = 1; i < 9; i++)
            {
                objects[i] = UnityEngine.Object.Instantiate(template.gameObject, template.parent);
                objects[i].name = "Num" + (i + 1);
            }
            for (int i = 0; i < 9; i++)
            {
                var number = CreateWidget<SudokuNumberWidget>(objects[i]);
                number.Init(i + 1, EnterDigit); _numbers.Add(number);
            }
            _hint.Init(_game);
            _allNotes.Init(_game);
            RefreshLabels();
        }
        protected override void OnRefresh()
        {
            base.OnRefresh();
            ResetToast();
            _game = (UserData as SudokuContext)?.Game ?? _game;

            _game.SetWindowActive(!SudokuPresenter.IsNavigating);
            _hint.Init(_game);
            _allNotes.Init(_game);
            AdSystem.EnterPage(AdIds.Tip);
            if (SudokuAllNotesWidget.HasAdUnit) AdSystem.EnterPage(AdIds.AllNotes);
            RefreshState();
            RefreshPauseIcon();
            LoadPlayIconAsync().Forget();
            AdapterUI();
        }

        //适配
        private void AdapterUI()
        {
            //1.layout 最大高度为 1850
            float layoutH = _layoutRect.rect.height;
            float offsetLayout = layoutH - 1950;
            offsetLayout = Mathf.Max(offsetLayout, 0f);
            _verticalLayoutGroup.padding.bottom = (int)offsetLayout;
            layoutH = _layoutRect.rect.height;
            //2.获取board 高度
            float boardH = layoutH * (4.9f / (1 + 1 + 0.7f + 4.9f));
            float scale = boardH / 1080f;
            scale = Mathf.Min(scale, 1f);
            _board.transform.localScale = new Vector3(scale, scale, 1f);
        }

        private void RefreshLanguage()
        {
            RefreshLabels(); 
            RefreshState();
        }
        private void RefreshLabels()
        {
            _undoLabel.text = LocalizationHelper.GetLocalText(LanguageKey.sudoku_ui_undo);
            _clearLabel.text = LocalizationHelper.GetLocalText(LanguageKey.sudoku_ui_clear);
            _notesLabel.text = LocalizationHelper.GetLocalText(LanguageKey.sudoku_ui_notes);
            _hintLabel.text = LocalizationHelper.GetLocalText(LanguageKey.sudoku_ui_hint);
        }
        protected override void OnClose()
        {
            ResetToast();
            GameModule.UI.CloseUI<UIGuide>();
            GameModule.UI.CloseUI<UIReward>();
            GameModule.UI.CloseUI<UIGameFailed>();
            GameModule.UI.CloseUI<UISettlement>();
            GameModule.UI.CloseUI<UIPalette>();
            GameModule.UI.CloseUI<UISetting>();
            SetBannerVisible(false);
            _game?.SetWindowActive(false);
            AdSystem.ExitPage(AdIds.Tip);
            if (SudokuAllNotesWidget.HasAdUnit) AdSystem.ExitPage(AdIds.AllNotes);
            base.OnClose();
        }
        private void RequestPopup(int eventId)
        {
            if (_game.IsAdShowing) return;
            _game.SaveGameProgress();
            // 弹窗由后续预制体接收入口事件，本窗口不生成临时 UI。
            GameEvent.Send(eventId);
            Log.Info("[UISudoku] 已触发界面入口事件: " + eventId);
        }
        private void EnterDigit(int digit)
        {
            if (!IsBoardReady || !_game.CanInteract) return;
            int cell = _game.SelectedCell;
            if (Session.IsLocked(cell))
            {
                if (!Session.IsGiven(cell)) ShowCorrectCellLockedToast();
                return;
            }
            bool notes = _game.NoteMode;
            if (!_game.EnterDigit(cell, digit, notes)) return;
            SudokuSettingsManager.Vibrate();
            if (digit == 0) return;
            if (notes) AudioSystem.Instance.PlayAudio(AudioDefine.btnClick_SFX);
            else AudioSystem.Instance.PlayDigit(Session, cell);
        }
        private void ShowCorrectCellLockedToast() =>
            ShowToast(LocalizationHelper.GetLocalText(LanguageKey.sudoku_ui_correct_locked));

        public void ShowToast(string message)
        {
            if (!IsOpen || _destroyed || _toastRect == null || string.IsNullOrEmpty(message)) return;
            ResetToast();
            _toastText.text = message;
            _toastRect.SetAsLastSibling();
            _toastRect.anchoredPosition = _toastPosition - Vector2.up * ToastMoveDistance;
            _toastRect.gameObject.SetActive(true);
            _toastSequence = DOTween.Sequence().SetUpdate(true).SetLink(_toastRect.gameObject);
            _toastSequence.Append(_toastRect.DOAnchorPos(_toastPosition, ToastInDuration).SetEase(DG.Tweening.Ease.OutCubic));
            _toastSequence.Join(_toastCanvas.DOFade(1f, ToastInDuration).SetEase(DG.Tweening.Ease.OutQuad));
            _toastSequence.AppendInterval(ToastHoldDuration);
            _toastSequence.Append(_toastCanvas.DOFade(0f, ToastOutDuration).SetEase(DG.Tweening.Ease.InQuad));
            _toastSequence.OnComplete(() =>
            {
                _toastSequence = null;
                ResetToast();
            });
        }

        private void ResetToast()
        {
            _toastSequence?.Kill(false);
            _toastSequence = null;
            if (_toastCanvas != null) _toastCanvas.alpha = 0f;
            if (_toastRect == null) return;
            _toastRect.anchoredPosition = _toastPosition;
            _toastRect.gameObject.SetActive(false);
        }

        private async UniTaskVoid OpenGameFailedAsync()
        {
            if (_openingGameFailed) return;
            _openingGameFailed = true;
            int version = OpenVersion;
            var context = new GameFailedContext(_game);
            using (UIInteractionLock.Acquire())
            {
                try
                {
                    var popup = await GameModule.UI.ShowUIAsyncAwait<UIGameFailed>(context);
                    if (!IsOpen || OpenVersion != version || !context.IsCurrent)
                        GameModule.UI.CloseUI<UIGameFailed>();
                    else if (popup == null) throw new InvalidOperationException("Failed to open UIGameFailed.");
                }
                catch (OperationCanceledException)
                {

                    _retryGameFailedAt = Time.unscaledTime + 1;
                }
                catch (Exception error)
                {
                    Debug.LogException(error);

                    _retryGameFailedAt = Time.unscaledTime + 5;
                }
                finally { _openingGameFailed = false; }
            }
        }

        private async UniTaskVoid OpenSettingsAsync()
        {
            if (_openingSettings || _game.IsAdShowing) return;
            _openingSettings = true;
            int version = OpenVersion;
            using (UIInteractionLock.Acquire())
            {
                try
                {
                    await GameModule.UI.ShowUIAsyncAwait<UISetting>();
                    if (!IsOpen || OpenVersion != version) GameModule.UI.CloseUI<UISetting>();
                }
                catch (OperationCanceledException) { }
                finally { _openingSettings = false; }
            }
        }
        private void RefreshState()
        {
            _bannerUnlocked = false;
            if (_game != null)
            {
                int wins = 0;
                for (int difficulty = 0; difficulty < 6; difficulty++)
                    wins += _game.Session.CompletedCount((SudokuDifficulty)difficulty);
                _bannerUnlocked = wins >= AdIds.BannerUnlockWins;
            }
            RefreshBanner();
            if (_game == null || !IsBoardReady) return;
            _level.text = _game.IsDaily ? string.Format(LocalizationHelper.GetLocalText(LanguageKey.daily_selected_date),
                _game.DailyDate.Month, _game.DailyDate.Day) : SudokuUIFormatting.Difficulty(Session.Difficulty);
            int filled = 0;
            for (int digit = 1; digit <= 9; digit++) _remaining[digit] = 9;
            for (int i = 0; i < 81; i++)
            {
                int value = Session.Value(i);
                if (value == 0) continue;
                filled++;
                if (Session.IsCorrect(i, value)) _remaining[value]--;
            }
            _progress.text = Session.IsComplete ? LocalizationHelper.GetLocalText(LanguageKey.sudoku_ui_complete) : string.Format(LocalizationHelper.GetLocalText(LanguageKey.sudoku_ui_progress), filled);
            _error.text = string.Format(LocalizationHelper.GetLocalText(LanguageKey.sudoku_ui_errors), _game.MistakeCount, _game.MistakeLimit);

            _board.Refresh(_game);
            _canEdit = CanEditSelection;
            for (int i = 0; i < _numbers.Count; i++)
                _numbers[i].RefreshDisplay(_canEdit, _remaining[i + 1], SudokuSettingsManager.Data);
            _undo.Interactable = _game.CanInteract && Session.CanUndo;
            _clear.Interactable = _canEdit;
            _notes.Interactable = _game.CanInteract;
            _pause.Interactable = !Session.IsComplete && !_game.IsAwaitingRevive && !_game.IsAdShowing;
            RefreshNoteMode();
            RefreshPauseIcon();
            _hint.RefreshDisplay();
            _allNotes.RefreshDisplay();
            RefreshTime();
        }
        private bool CanEditSelection => _game.CanInteract && _game.SelectedCell >= 0 && !Session.IsGiven(_game.SelectedCell);

        private void RefreshSelection()
        {
            if (_game == null || !IsBoardReady) return;
            _board.RefreshSelection();
            if (_canEdit == CanEditSelection) return;
            _canEdit = CanEditSelection;
            _clear.Interactable = _canEdit;
            for (int i = 0; i < _numbers.Count; i++)
                _numbers[i].SetInteractable(_canEdit && _remaining[i + 1] > 0);
        }

        private void RefreshCellNotes(int cell)
        {
            if (_game == null || !IsBoardReady) return;
            _board.RefreshCellNotes(cell);
            _undo.Interactable = _game.CanInteract && Session.CanUndo;
            _allNotes.RefreshDisplay();
        }

        private void RefreshNoteMode()
        {
            if (_game == null) return;
            _noteState.text = LocalizationHelper.GetLocalText(_game.NoteMode ? LanguageKey.sudoku_ui_on : LanguageKey.sudoku_ui_off);
            _noteStateColor.SetRole(_game.NoteMode ? SudokuThemeRole.Accent : SudokuThemeRole.MutedText);
        }

        private void RefreshPauseIcon()
        {
            if (_pauseIcon != null)
                _pauseIcon.sprite = _game != null && _game.IsPaused && _playSprite != null ? _playSprite : _pauseSprite;
        }
        private async UniTaskVoid LoadPlayIconAsync()
        {
            if (_playSprite != null || _loadingPlayIcon || _destroyed) return;
            _loadingPlayIcon = true;
            Sprite asset = null;
            try
            {
                var token = gameObject.GetCancellationTokenOnDestroy();
                asset = await GameModule.Resource.LoadAssetAsync<Sprite>("Sudoku_icon_play", token);
                token.ThrowIfCancellationRequested();
                if (_destroyed) return;
                if (asset == null) throw new InvalidOperationException("继续游戏图标加载失败。");
                _playSprite = asset; asset = null;
                // 异步加载完成后按当前状态刷新，快速连点也不会留下旧状态的图标。
                RefreshPauseIcon();
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { Debug.LogException(error); }
            finally
            {
                if (asset != null) GameModule.Resource.UnloadAsset(asset);
                _loadingPlayIcon = false;
            }
        }
        protected override void OnDestroy()
        {
            _destroyed = true;
            ResetToast();
            GameSDK.SDK.DestroyBanner();
            if (_pauseIcon != null) _pauseIcon.sprite = _pauseSprite;
            if (_playSprite != null) GameModule.Resource.UnloadAsset(_playSprite);
            _playSprite = null;
            base.OnDestroy();
        }
        private void RefreshTime()
        {
            long seconds = (long)_game.ElapsedSeconds;
            if (seconds == _displaySecond) return;
            _displaySecond = seconds;
            _time.text = SudokuUIFormatting.Time(_game.ElapsedSeconds);
        }
        private void RefreshBanner()
        {
            SetBannerVisible(_bannerUnlocked && IsOpen && Visible && IsBoardReady &&
                _game.CanInteract && !SudokuPresenter.IsNavigating && !UIInteractionLock.IsLocked &&
                GameModule.UI.GetTopWindow((int)UILayer.UI) == WindowName &&
                string.IsNullOrEmpty(GameModule.UI.GetTopWindow((int)UILayer.Top)) &&
                string.IsNullOrEmpty(GameModule.UI.GetTopWindow((int)UILayer.Tips)));
        }

        private void SetBannerVisible(bool visible)
        {
            visible &= !string.IsNullOrWhiteSpace(AdIds.Banner);
            if (_bannerRequested == visible) return;
            _bannerRequested = visible;
            if (visible) GameSDK.SDK.ShowBanner(AdIds.Banner);
            else
            {
                string reason = _game.IsSuspended ? "background" : !IsOpen || !_game.IsWindowActive ? "leave_round" :
                    _game.Session.IsComplete ? "round_complete" : _game.IsPaused ? "pause" : "covered";
                GameSDK.AdTelemetry.BannerHidden(reason);
                GameSDK.SDK.HideBanner();
            }
        }

        protected override void OnUpdate()
        {
            RefreshBanner();
            if (_game == null || !IsBoardReady) return;
            if (IsOpen && Visible && _game.IsWindowActive && _game.IsAwaitingRevive &&
                !_game.IsPaused && !_game.IsSuspended && !_game.IsAdShowing &&
                !SudokuPresenter.IsNavigating && !UIInteractionLock.IsLocked &&
                GameModule.UI.GetTopWindow((int)UILayer.UI) == WindowName &&
                string.IsNullOrEmpty(GameModule.UI.GetTopWindow((int)UILayer.Top)) &&
                string.IsNullOrEmpty(GameModule.UI.GetTopWindow((int)UILayer.Tips)) &&
                !_openingGameFailed && Time.unscaledTime >= _retryGameFailedAt)
                OpenGameFailedAsync().Forget();
            if (IsOpen && _game.Session.IsComplete && _game.Settlement != null &&
                _shownSettlement != _game.Settlement.id && !_openingSettlement && !SudokuPresenter.IsNavigating &&
                Time.unscaledTime >= _retrySettlementAt)
                OpenSettlementAsync().Forget();
#if !TE_RELEASE
            if (GMSingle.IsPanelOpen) return;
#endif
            _game.Tick(Time.unscaledDeltaTime); RefreshTime();
            if (!_game.CanInteract || UIInteractionLock.IsLocked || !Input.anyKeyDown) return;
            var focused = EventSystem.current?.currentSelectedGameObject;
            if (focused != null && focused.activeInHierarchy && focused.GetComponentInParent<TMP_InputField>() != null) return;
            for (int d = 1; d <= 9; d++)
                if (Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha0 + d)) || Input.GetKeyDown((KeyCode)((int)KeyCode.Keypad0 + d))) EnterDigit(d);
            if (Input.GetKeyDown(KeyCode.Backspace) || Input.GetKeyDown(KeyCode.Delete)) EnterDigit(0);
            if (Input.GetKeyDown(KeyCode.N)) _game.ToggleNotes();
            int next = _game.SelectedCell;
            if (Input.GetKeyDown(KeyCode.LeftArrow)) next = Math.Max(0, next - 1);
            if (Input.GetKeyDown(KeyCode.RightArrow)) next = Math.Min(80, next + 1);
            if (Input.GetKeyDown(KeyCode.UpArrow)) next = Math.Max(0, next - 9);
            if (Input.GetKeyDown(KeyCode.DownArrow)) next = Math.Min(80, next + 9);
            if (next != _game.SelectedCell) _game.SelectCell(next);
        }

        private async UniTaskVoid OpenSettlementAsync()
        {
            _openingSettlement = true;
            var result = _game.Settlement;
            int version = OpenVersion;
            try
            {
                // 保留最后一次行列宫完成波纹，再展示结算。
                await UniTask.Delay(650, ignoreTimeScale: true, cancellationToken: CloseToken);
                if (!IsOpen || version != OpenVersion || !ReferenceEquals(result, _game.Settlement) || SudokuPresenter.IsNavigating) return;
                using (UIInteractionLock.Acquire())
                {
                    GameModule.UI.CloseUI<UIPalette>(); GameModule.UI.CloseUI<UISetting>();
                    var popup = await GameModule.UI.ShowUIAsyncAwait<UISettlement>(new SettlementContext(_game, result));
                    if (!IsOpen || version != OpenVersion || !ReferenceEquals(result, _game.Settlement)) GameModule.UI.CloseUI<UISettlement>();
                    else if (popup != null) _shownSettlement = result.id;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { Debug.LogException(error); _retrySettlementAt = Time.unscaledTime + 5; }
            finally { _openingSettlement = false; }
        }
    }
}
