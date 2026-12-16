using GameLogic.Sudoku;
using TMPro;
using UnityEngine;

namespace GameLogic
{
    public sealed class NoteItem : UIWidget
    {
        private TMP_Text _text;
        private UIThemeColor _color;
        private SudokuTextSize? _textSize;

        protected override void ScriptGenerator()
        {
            base.ScriptGenerator();
            _text = FindChildComponent<TMP_Text>("m_tmp_Notes");
            _text.raycastTarget = false;
            _color = UIThemeColor.Bind(_text, SudokuThemeRole.MutedText);
        }

        internal void SetDigit(int digit)
        {
            // 原设计每格宽 110，笔记宽 30、间隔 10，中心距随棋格等比缩放。
            const float step = 40f / 110f;
            int index = digit - 1;
            var center = new Vector2(0.5f + (index % 3 - 1) * step, 0.5f + (1 - index / 3) * step);
            rectTransform.anchorMin = rectTransform.anchorMax = center;
            rectTransform.anchoredPosition = Vector2.zero;
            _text.text = digit.ToString();
        }

        internal void Refresh(bool highlighted, SudokuTextSize size)
        {
            if (_textSize != size)
            {
                _textSize = size;
                var style = SudokuTextStyle.ForSize(size);
                _text.enableAutoSizing = false;
                _text.enableWordWrapping = true;
                _text.fontSize = style.NoteSize;
                _text.characterSpacing = style.CharacterSpacing;
                _text.lineSpacing = style.LineSpacing;
            }
            _color.SetRole(highlighted ? SudokuThemeRole.Accent : SudokuThemeRole.MutedText);
        }
    }
}
