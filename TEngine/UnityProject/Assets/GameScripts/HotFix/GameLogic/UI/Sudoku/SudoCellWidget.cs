using System;
using GameLogic.Sudoku;
using TMPro;

namespace GameLogic
{
    public sealed class SudoCellWidget : UIWidget
    {
        private XYButton _button;
        private TMP_Text _value;
        private UnityEngine.Transform _noteGrid;
        private SudokuNoteItemPool _notePool;
        private readonly NoteItem[] _noteItems = new NoteItem[9];
        private UIThemeColor _backgroundColor, _valueColor;
        private Action _clicked;
        private SudokuTextSize? _appliedTextSize;
        private int _shownValue = -1, _noteMask, _highlightMask;
        private SudokuTextSize _noteSize;
        protected override void ScriptGenerator()
        {
            base.ScriptGenerator();
            _button = CreateWidget<XYButton>(gameObject);
            _value = FindChildComponent<TMP_Text>("m_tmp_Value");
            _noteGrid = FindChild("m_noteGrid");
            _backgroundColor = gameObject.GetComponent<UIThemeColor>();
            _valueColor = _value.GetComponent<UIThemeColor>();
            _button.OnAddListener(() => _clicked?.Invoke());
        }
        internal void Bind(Action clicked, SudokuNoteItemPool notePool)
        {
            _clicked = clicked;
            _notePool = notePool;
        }
        public void SetCompletionFlash(float weight) => _backgroundColor.SetOverlay(SudokuThemeRole.CompletionFlash, weight);
        public void Refresh(SudokuSession session, int index, int selected, bool canInteract)
        {
            int value = session.Value(index);
            var settings = SudokuSettingsManager.Data;
            ApplyTextSize(settings.textSize);
            if (_shownValue != value)
            {
                _shownValue = value;
                _value.text = value == 0 ? "" : value.ToString();
            }
            _valueColor.SetRole(value != 0 && !session.IsCorrect(index, value) ? SudokuThemeRole.Error : session.IsGiven(index) ? SudokuThemeRole.Text : SudokuThemeRole.Accent);
            RefreshHighlight(session, index, selected);
            _button.Interactable = canInteract;
        }

        internal void RefreshHighlight(SudokuSession session, int index, int selected)
        {
            int value = session.Value(index);
            int selectedValue = selected >= 0 ? session.Value(selected) : 0;
            var settings = SudokuSettingsManager.Data;
            bool related = selected >= 0 && (index / 9 == selected / 9 || index % 9 == selected % 9 || SudokuBoard.Box(index) == SudokuBoard.Box(selected));
            _backgroundColor.SetRole(index == selected ? SudokuThemeRole.SelectedCell :
                settings.highlightSameNumber && selectedValue != 0 && value == selectedValue ? SudokuThemeRole.Matching :
                settings.highlightRelated && related ? SudokuThemeRole.RelatedCell : SudokuThemeRole.Surface);
            RefreshNotes(value == 0 ? session.Notes(index) : 0, settings.highlightSameNote ? selectedValue : 0, settings.textSize);
        }
        private void ApplyTextSize(SudokuTextSize size)
        {
            if (_appliedTextSize == size) return;
            _appliedTextSize = size;
            var style = SudokuTextStyle.ForSize(size);
            _value.enableAutoSizing = false;
            _value.fontSize = style.ValueSize;
        }
        private void RefreshNotes(int mask, int highlightDigit, SudokuTextSize size)
        {
            int highlight = mask & (1 << highlightDigit);
            int changed = (_noteMask ^ mask) | (_highlightMask ^ highlight);
            if (changed == 0 && (mask == 0 || size == _noteSize)) return;
            if (size != _noteSize) changed |= mask;
            _noteMask = mask;
            _highlightMask = highlight;
            _noteSize = size;
            for (int i = 0; i < _noteItems.Length; i++)
            {
                int digit = i + 1;
                int bit = 1 << digit;
                if ((changed & bit) == 0) continue;
                if ((mask & bit) == 0)
                {
                    _notePool.Return(_noteItems[i]);
                    _noteItems[i] = null;
                    continue;
                }
                var item = _noteItems[i] ??= _notePool.Rent(_noteGrid, digit);
                item.Refresh(digit == highlightDigit, size);
                if (!item.Visible) item.Visible = true;
            }
        }
        private void ReleaseNotes() => RefreshNotes(0, 0, _noteSize);
        protected override void OnClose()
        {
            ReleaseNotes();
            base.OnClose();
        }
        protected override void OnDestroy()
        {
            ReleaseNotes();
            _notePool = null;
            base.OnDestroy();
        }
    }
}
