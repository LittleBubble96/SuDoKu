using System;
using Cysharp.Threading.Tasks;
using GameLogic.Localization;
using GameLogic.Sudoku;
using TEngine;
using TMPro;
using UnityEngine;

namespace GameLogic
{
    public sealed class SudokuAllNotesWidget : UIWidget
    {
        private XYButton _button;
        private TMP_Text _label, _loadingLabel, _adLabel;
        private Transform _loading, _ready;
        private RectTransform _spinner;
        private Animation _spinnerAnimation;
        private Animator _spinnerAnimator;
        private UnityEngine.UI.Image _icon;
        private CanvasGroup _display;
        private SudokuGameController _game;
        private Sprite _originalIcon, _loadedIcon;
        private bool _using, _loadingIcon, _destroyed;
        public static bool HasAdUnit => !string.IsNullOrWhiteSpace(AdIds.AllNotes);

        protected override void ScriptGenerator()
        {
            base.ScriptGenerator();
            _button = CreateWidget<XYButton>(gameObject);
            _label = FindChildComponent<TMP_Text>("m_text");
            _loadingLabel = FindChildComponent<TMP_Text>("Sign/m_Ad/Loading/m_text");
            _adLabel = FindChildComponent<TMP_Text>("Sign/m_Ad/Ready/m_text");
            _loading = FindChild("Sign/m_Ad/Loading");
            _ready = FindChild("Sign/m_Ad/Ready");
            _spinner = FindChildComponent<RectTransform>("Sign/m_Ad/Loading/icon");
            _spinnerAnimation = _spinner.GetComponent<Animation>();
            _spinnerAnimator = _spinner.GetComponent<Animator>();
            _icon = FindChildComponent<UnityEngine.UI.Image>("Icon");
            _icon.preserveAspect = true;
            _originalIcon = _icon.sprite;
            _display = gameObject.GetComponent<CanvasGroup>();
            if (_display == null) _display = gameObject.AddComponent<CanvasGroup>();
            UIThemeColor.Bind(_label, SudokuThemeRole.MutedText);
            UIThemeColor.Bind(_icon, SudokuThemeRole.Accent);
            UIThemeColor.Bind(_loadingLabel, SudokuThemeRole.Accent);
            UIThemeColor.Bind(_adLabel, SudokuThemeRole.Accent);
            UIThemeColor.Bind(FindChildComponent<UnityEngine.UI.Image>("Sign/m_Ad"), SudokuThemeRole.Related);
            UIThemeColor.Bind(_spinner.GetComponent<UnityEngine.UI.Image>(), SudokuThemeRole.Accent);
            UIThemeColor.Bind(FindChildComponent<UnityEngine.UI.Image>("Sign/m_Ad/Ready/icon"), SudokuThemeRole.Accent);
            _button.OnAddListener(() => UseAsync().Forget());
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            AdSystem.StateChanged += OnAdStateChanged;
        }

        public void Init(SudokuGameController game)
        {
            _game = game;
            RefreshDisplay();
            LoadIconAsync().Forget();
        }

        public void RefreshDisplay()
        {
            if (_destroyed || _game == null) return;
            _label.text = LocalizationHelper.GetLocalText(LanguageKey.sudoku_ui_all_notes);
            _loadingLabel.text = LocalizationHelper.GetLocalText(LanguageKey.sudoku_ui_loading);
            _adLabel.text = LocalizationHelper.GetLocalText(LanguageKey.sudoku_ui_ad);
            var state = HasAdUnit ? AdSystem.GetState(AdIds.AllNotes) : RewardedAdState.Idle;
            bool loading = HasAdUnit && state == RewardedAdState.Loading;
            _loading.gameObject.SetActive(loading);
            _ready.gameObject.SetActive(!loading);
            bool canUse = !_using && HasAdUnit && _game.CanFillAllNotes;
            _button.Interactable = canUse && state != RewardedAdState.Loading && state != RewardedAdState.Showing;
            _display.alpha = canUse || loading ? 1f : .45f;
        }

        private async UniTaskVoid UseAsync()
        {
            if (_using || _destroyed || !HasAdUnit || _game == null || !_game.CanFillAllNotes) return;
            if (!AdSystem.IsAdAvailable(AdIds.AllNotes))
            {
                AdSystem.Preload(AdIds.AllNotes);
                RefreshDisplay();
                return;
            }
            _using = true;
            var game = _game;
            int revision = game.LevelRevision, version = OwnerWindow.OpenVersion;
            game.SetAdShowing(true);
            RefreshDisplay();
            try
            {
                bool rewarded = await AdSystem.ShowRewardedAdAsync(AdIds.AllNotes);
                game.SetAdShowing(false);
                if (_destroyed || !ReferenceEquals(game, _game) || OwnerWindow?.IsOpen != true ||
                    OwnerWindow.OpenVersion != version || game.LevelRevision != revision) return;
                if (game.TryFillAllNotes(rewarded, revision)) SudokuSettingsManager.Vibrate();
            }
            catch (Exception error) { Log.Error("[SudokuAllNotes] " + error); }
            finally
            {
                if (game.IsAdShowing) game.SetAdShowing(false);
                _using = false;
                if (!_destroyed) RefreshDisplay();
            }
        }

        private async UniTaskVoid LoadIconAsync()
        {
            if (_loadingIcon || _loadedIcon != null || _destroyed) return;
            _loadingIcon = true;
            Sprite asset = null;
            try
            {
                var token = gameObject.GetCancellationTokenOnDestroy();
                asset = await GameModule.Resource.LoadAssetAsync<Sprite>("Sudoku_icon_all_notes", token);
                token.ThrowIfCancellationRequested();
                if (_destroyed) return;
                if (asset == null) throw new InvalidOperationException("Failed to load all notes icon.");
                _loadedIcon = asset; asset = null;
                _icon.sprite = _loadedIcon;
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { Debug.LogException(error); }
            finally
            {
                if (asset != null) GameModule.Resource.UnloadAsset(asset);
                _loadingIcon = false;
            }
        }

        private void OnAdStateChanged(string id)
        {
            if (HasAdUnit && id == AdIds.AllNotes) RefreshDisplay();
        }

        protected override void OnUpdate()
        {
            if (_spinner.gameObject.activeInHierarchy && HasAdUnit && AdSystem.IsLoading(AdIds.AllNotes) &&
                (_spinnerAnimation == null || !_spinnerAnimation.enabled) &&
                (_spinnerAnimator == null || !_spinnerAnimator.enabled))
                _spinner.Rotate(0, 0, -240f * Time.unscaledDeltaTime);
        }

        protected override void OnDestroy()
        {
            _destroyed = true;
            AdSystem.StateChanged -= OnAdStateChanged;
            if (_icon != null) _icon.sprite = _originalIcon;
            if (_loadedIcon != null) GameModule.Resource.UnloadAsset(_loadedIcon);
            _loadedIcon = null;
            base.OnDestroy();
        }
    }
}