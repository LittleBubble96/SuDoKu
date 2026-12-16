using System;
using System.Collections.Generic;
using GameLogic.Sudoku;
using UnityEngine;

namespace GameLogic
{
    public sealed class SudokuBoardWidget : UIWidget
    {
        private readonly List<SudoCellWidget> _cells = new List<SudoCellWidget>(SudokuBoard.CellCount);
        private readonly RectTransform[] _vertical = new RectTransform[10], _horizontal = new RectTransform[10];
        private Canvas _canvas;
        private Rect _lastBounds;
        private float _lastScale;
        private int _screenWidth, _screenHeight;
        private bool? _paused;
        private readonly Vector2[] _lineSizes = new Vector2[10];
        // 每圈先变浅色再恢复，随后播放外一圈。单位：秒。
        private const float CompletionFadeIn = 0.06f;
        private const float CompletionFadeOut = 0.12f;
        private const float CompletionStepDelay = 0.05f;
        private readonly int[] _waveSteps = new int[SudokuBoard.CellCount];
        private float _waveElapsed, _waveDuration;
        private int _levelRevision, _waveOrigin;
        private SudokuCompletedRegion _waveRegions;
        private bool _wavePlaying;
        private SudokuGameController _game;
        private SudokuNoteItemPool _notePool;
        public bool IsReady => _cells.Count == SudokuBoard.CellCount;
        public int CellCount => _cells.Count;
        protected override void RegisterEvent()
        {
            base.RegisterEvent();
            AddUIEvent<SudokuGameController, int, SudokuCompletedRegion>(EventDefine.SudokuRegionsCompleted, PlayCompletion);
            SudokuThemeManager.Changed += RefreshTheme;
        }
        protected override void OnCreate()
        {
            base.OnCreate();
            _canvas = rectTransform.GetComponentInParent<Canvas>(true).rootCanvas;
            var template = FindChild("SudoCell");
            if (template == null) throw new InvalidOperationException("棋盘缺少 SudoCell 模板。");
            template.gameObject.SetActive(false);
            var noteTemplate = FindChild("NoteItem");
            if (noteTemplate == null) throw new InvalidOperationException("棋盘缺少 NoteItem 模板。");
            _notePool = new SudokuNoteItemPool(this, noteTemplate.gameObject);
            for (int i = 0; i < 10; i++)
            {
                _vertical[i] = FindChildComponent<RectTransform>("Vertical" + i);
                _horizontal[i] = FindChildComponent<RectTransform>("Horizontal" + i);
                if (_vertical[i] == null || _horizontal[i] == null) throw new InvalidOperationException("棋盘网格线缺失: " + i);
                _lineSizes[i] = new Vector2(_vertical[i].rect.width, _horizontal[i].rect.height);
                if (i % 3 == 0)
                {
                    // 只加强局内宫线和外框，保留各主题的色调。
                    _lineSizes[i] += Vector2.one;
                    _vertical[i].GetComponent<UIThemeColor>().SetOverlay(SudokuThemeRole.Text, 0.25f);
                    _horizontal[i].GetComponent<UIThemeColor>().SetOverlay(SudokuThemeRole.Text, 0.25f);
                }
            }
            for (int i = 0; i < SudokuBoard.CellCount; i++)
            {
                int index = i;
                var cell = CreateWidgetByPrefab<SudoCellWidget>(template.gameObject, transform);
                cell.gameObject.name = "Cell" + i;
                cell.Bind(() => _game?.SelectCell(index), _notePool);
                _cells.Add(cell);
            }
            for (int i = 0; i < _vertical.Length; i++)
            {
                _vertical[i].SetAsLastSibling();
                _horizontal[i].SetAsLastSibling();
            }
            LayoutBoard();
        }
        public void Refresh(SudokuGameController game)
        {
            if (_game != game || _levelRevision != game.LevelRevision || !CanAnimate(game) ||
                (_wavePlaying && (game.Session.CompletedRegions(_waveOrigin) & _waveRegions) != _waveRegions))
                StopCompletion();
            _game = game;
            _levelRevision = game.LevelRevision;
            for (int i = 0; i < _cells.Count; i++) _cells[i].Refresh(game.Session, i, game.SelectedCell, game.CanInteract);
            if (_paused == game.IsPaused) return;
            _paused = game.IsPaused;
            foreach (var cell in _cells) cell.Visible = !game.IsPaused;
        }

        internal void RefreshCellNotes(int index) =>
            _cells[index].RefreshHighlight(_game.Session, index, _game.SelectedCell);

        internal void RefreshSelection()
        {
            for (int i = 0; i < _cells.Count; i++)
                _cells[i].RefreshHighlight(_game.Session, i, _game.SelectedCell);
        }
        protected override void OnUpdate()
        {
            if (rectTransform.hasChanged || _screenWidth != Screen.width || _screenHeight != Screen.height ||
                !Mathf.Approximately(_lastScale, _canvas.scaleFactor)) LayoutBoard();
            if (!_wavePlaying) return;
            if (!CanAnimate(_game)) { StopCompletion(); return; }
            _waveElapsed += Time.unscaledDeltaTime;
            UpdateCompletion();
        }
        private void RefreshTheme()
        {
            if (_game != null && OwnerWindow.IsOpen) Refresh(_game);
        }
        private static bool CanAnimate(SudokuGameController game) =>
            game != null && game.IsWindowActive && !game.IsPaused && !game.IsSuspended && !game.IsAdShowing;

        private void PlayCompletion(SudokuGameController game, int origin, SudokuCompletedRegion regions)
        {
            if (_game != game || _levelRevision != game.LevelRevision || !IsReady || !CanAnimate(game)) return;
            StopCompletion();
            _waveOrigin = origin; _waveRegions = regions;
            int maxStep = 0;
            for (int i = 0; i < _cells.Count; i++)
            {
                // 行、列、宫的并集：每格只加入一次，交叉位置不会重复闪烁。
                _waveSteps[i] = SudokuCompletion.WaveStep(origin, i, regions);
                maxStep = Math.Max(maxStep, _waveSteps[i]);
            }
            _waveElapsed = 0;
            _waveDuration = maxStep * CompletionStepDelay + CompletionFadeIn + CompletionFadeOut;
            _wavePlaying = true;
        }
        private void UpdateCompletion()
        {
            if (_waveElapsed >= _waveDuration) { StopCompletion(); return; }
            for (int i = 0; i < _cells.Count; i++)
            {
                if (_waveSteps[i] < 0) continue;
                float localTime = _waveElapsed - _waveSteps[i] * CompletionStepDelay;
                float weight = localTime <= 0 ? 0 : localTime < CompletionFadeIn
                    ? localTime / CompletionFadeIn
                    : 1 - (localTime - CompletionFadeIn) / CompletionFadeOut;
                _cells[i].SetCompletionFlash(Mathf.Clamp01(weight));
            }
        }
        private void StopCompletion()
        {
            if (!_wavePlaying) return;
            _wavePlaying = false;
            foreach (var cell in _cells) cell.SetCompletionFlash(0);
        }
        protected override void OnClose()
        {
            StopCompletion();
            base.OnClose();
        }
        protected override void OnDestroy()
        {
            SudokuThemeManager.Changed -= RefreshTheme;
            StopCompletion();
            base.OnDestroy();
        }
        private void LayoutBoard()
        {
            Rect bounds = rectTransform.rect;
            float scale = _canvas.scaleFactor;
            if (bounds.width <= 0 || bounds.height <= 0 || scale <= 0) return;

            rectTransform.hasChanged = false;
            _screenWidth = Screen.width;
            _screenHeight = Screen.height;
            // 棋盘原点也可能落在半像素处，按屏幕坐标对齐线条边缘。
            var camera = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
            Vector2 origin = RectTransformUtility.WorldToScreenPoint(camera,
                rectTransform.TransformPoint(new Vector3(bounds.xMin, bounds.yMax)));
            bounds.position = new Vector2(origin.x, -origin.y);
            if (bounds == _lastBounds && Mathf.Approximately(scale, _lastScale)) return;
            _lastBounds = bounds;
            _lastScale = scale;

            Vector2 cellSize = bounds.size / 9f;
            for (int i = 0; i < _cells.Count; i++)
            {
                var position = new Vector2(i % 9 * cellSize.x, -(i / 9) * cellSize.y);
                Place(_cells[i].rectTransform, position, cellSize);
            }

            for (int i = 0; i < _vertical.Length; i++)
            {
                int minimum = i % 3 == 0 ? 2 : 1;
                float width = LineThickness(_lineSizes[i].x, minimum, scale);
                float height = LineThickness(_lineSizes[i].y, minimum, scale);
                float x = LineStart(bounds.x, bounds.width, i, width, scale);
                float y = LineStart(bounds.y, bounds.height, i, height, scale);
                Place(_vertical[i], new Vector2(x, 0), new Vector2(width, bounds.height));
                Place(_horizontal[i], new Vector2(0, -y), new Vector2(bounds.width, height));
            }
        }

        private static float LineThickness(float size, int minimumPixels, float scale) =>
            Mathf.Max(minimumPixels, Mathf.RoundToInt(size * scale)) / scale;

        private static float LineStart(float origin, float length, int index, float thickness, float scale)
        {
            float start = Mathf.Clamp(index * length / 9f - thickness / 2, 0, length - thickness);
            return (Mathf.Round(origin + start * scale) - origin) / scale;
        }

        private static void Place(RectTransform rect, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = position; rect.sizeDelta = size;
        }
    }
}
