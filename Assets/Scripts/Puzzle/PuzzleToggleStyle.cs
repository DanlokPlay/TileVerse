using UnityEngine;
using UnityEngine.UI;

// Refreshes only when a setting changes; no animation or per-frame work.
public sealed class PuzzleToggleStyle : MonoBehaviour
{
    [SerializeField] private Toggle toggle;
    [SerializeField] private Image track;
    [SerializeField] private Image thumb;
    private bool listening;

    public void Configure(Toggle control, Image background, Image handle)
    {
        Unbind();
        toggle = control;
        track = background;
        thumb = handle;
        if (isActiveAndEnabled) Bind();
        Refresh(control.isOn);
    }

    private void OnEnable() => Bind();
    private void OnDisable() => Unbind();

    public void Refresh()
    {
        if (toggle != null) Refresh(toggle.isOn);
    }

    private void Bind()
    {
        if (toggle == null || listening) return;
        toggle.onValueChanged.AddListener(Refresh);
        listening = true;
        Refresh(toggle.isOn);
    }

    private void Unbind()
    {
        if (toggle != null && listening) toggle.onValueChanged.RemoveListener(Refresh);
        listening = false;
    }

    private void Refresh(bool selected)
    {
        if (track == null || thumb == null) return;
        track.color = selected ? PuzzleSettingsView.AccentColor : new Color(0.25f, 0.28f, 0.33f);
        thumb.color = selected ? new Color(0.14f, 0.12f, 0.09f) : PuzzleSettingsView.TextColor;
        var offset = (track.rectTransform.rect.width - thumb.rectTransform.rect.width) * 0.5f - 4f;
        thumb.rectTransform.anchoredPosition = new Vector2(selected ? offset : -offset, 0f);
    }
}
