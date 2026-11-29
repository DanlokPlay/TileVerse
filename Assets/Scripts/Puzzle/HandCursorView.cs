using System;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

internal enum HandCursorIcon
{
    Arrow, Hover, Pinch, Click, DoubleClick, Grab, ScrollUp, ScrollDown, Pause
}

internal sealed class HandCursorView
{
    private static readonly Sprite[] Sprites = new Sprite[Enum.GetValues(typeof(HandCursorIcon)).Length];
    private readonly Canvas canvas;
    private readonly Image icon;

    public HandCursorView()
    {
        canvas = new GameObject("Hand Cursor", typeof(Canvas)).GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        icon = new GameObject("Pointer", typeof(Image)).GetComponent<Image>();
        icon.transform.SetParent(canvas.transform, false);
        icon.raycastTarget = false;
    }

    public static Sprite SpriteFor(HandCursorIcon kind)
    {
        ref var sprite = ref Sprites[(int)kind];
        if (sprite == null)
        {
            if (kind == HandCursorIcon.Arrow && HandTrackingController.Supported) sprite = WindowsCursorImage.LoadArrow();
            if (sprite == null) sprite = Resources.Load<Sprite>("HandCursor/" + kind);
        }
        return sprite;
    }

    public void Show(Vector2 position, bool showGestures, HandCursorIcon kind)
    {
        if (!canvas.gameObject.activeSelf) canvas.gameObject.SetActive(true);
        var sprite = SpriteFor(showGestures ? kind : HandCursorIcon.Arrow);
        if (icon.sprite != sprite)
        {
            icon.sprite = sprite;
            var size = sprite.rect.size;
            icon.rectTransform.sizeDelta = showGestures ? Vector2.one * 50f : size;
            icon.rectTransform.pivot = Vector2.Scale(sprite.pivot, new Vector2(1f / size.x, 1f / size.y));
        }
        icon.rectTransform.position = position;
    }

    public void Hide()
    {
        if (canvas != null) canvas.gameObject.SetActive(false);
    }

    public void Destroy()
    {
        if (canvas != null) Object.Destroy(canvas.gameObject);
    }

}
