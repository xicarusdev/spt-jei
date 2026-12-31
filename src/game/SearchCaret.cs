using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace XicarusJei;

// The stock caret mesh in a dynamically-created TMP field does not inherit the text's pivot.
// Keep TMP handling composition, scrolling, selection and hotkeys. Draw only the insertion point
// in its masked viewport. This component never blocks a pointer or modifies the text.
internal static class SearchCaret
{
    static TMP_InputField input;
    static TextMeshProUGUI text;
    static RectTransform viewport;
    static Image caret;
    static int previous;
    static string value;
    static double blink;
    static bool selected, hadFocus, dirty;

    internal static void Attach(TMP_InputField field, TextMeshProUGUI label, RectTransform view)
    {
        Forget();
        input = field;
        text = label;
        viewport = view;
        label.alignment = TextAlignmentOptions.Left;
        label.margin = Vector4.zero;
        field.customCaretColor = true;
        field.caretColor = Color.clear;
        caret = Panel.Node("insertion", view).gameObject.AddComponent<Image>();
        caret.raycastTarget = false;
        caret.color = Panel.Paint(Look.Bright, 1);
        caret.enabled = false;
        dirty = true;
    }

    internal static void Forget()
    {
        input = null;
        text = null;
        viewport = null;
        caret = null;
        hadFocus = selected = false;
        previous = -1;
        value = null;
    }

    internal static void Late(bool focus)
    {
        if (caret == null)
            return;
        bool now = focus && input != null && text != null && viewport != null && input.isFocused;
        if (!now)
        {
            if (hadFocus || caret.enabled)
                caret.enabled = false;
            hadFocus = false;
            return;
        }

        var position = input.caretPosition;
        bool range = input.selectionAnchorPosition != input.selectionFocusPosition;
        var typed = input.text;
        if (!hadFocus || previous != position || value != typed || range != selected)
        {
            blink = Time.realtimeSinceStartupAsDouble;
            dirty = true;
        }

        hadFocus = true;
        previous = position;
        selected = range;
        value = typed;
        var on = CaretLayout.Lit(Time.realtimeSinceStartupAsDouble - blink, true, range);
        if (caret.enabled != on)
            caret.enabled = on;
        if (!on)
            return;
        if (dirty)
        {
            text.ForceMeshUpdate();
            dirty = false;
        }

        Rect r = viewport.rect;
        Vector3 Local(float x, float y) => viewport.InverseTransformPoint(text.rectTransform.TransformPoint(new Vector3(x, y, 0)));
        float x0 = 0, baseY = r.height * .5f + text.fontSize * .32f, asc = 0, desc = 0;
        var data = text.textInfo;
        if (data != null && data.characterCount > 0 && data.characterInfo != null && data.characterInfo.Length > 0)
        {
            // TMP's final zero-width character follows the actual text.
            var chars = data.characterInfo;
            var i = Mathf.Clamp(position - 1, 0, Mathf.Min(chars.Length, data.characterCount) - 1);
            var tmpCharacterInfo = chars[i];
            var b = Local(position == 0 ? tmpCharacterInfo.origin : tmpCharacterInfo.xAdvance, tmpCharacterInfo.baseLine);
            x0 = b.x - r.xMin;
            baseY = r.yMax - b.y;
            asc = r.yMax - Local(0, tmpCharacterInfo.ascender).y;
            desc = r.yMax - Local(0, tmpCharacterInfo.descender).y;
        }

        if (string.IsNullOrEmpty(typed))
        {
            x0 = 0;
            asc = desc = 0;
            baseY = r.height * .5f + text.fontSize * .32f;
        }

        var box = CaretLayout.Fit(
            x0,
            baseY,
            asc,
            desc,
            r.width,
            r.height,
            text.fontSize,
            text.canvas != null ? text.canvas.scaleFactor : 1);
        Panel.Put(caret.rectTransform, box.x, box.y, box.width, box.height);
    }
}
