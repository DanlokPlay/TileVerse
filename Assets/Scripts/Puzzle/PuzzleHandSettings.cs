using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

internal sealed class PuzzleHandSettings
{
    private enum PageKind { Puzzle, Display, Hand, Camera }

    private static readonly Color Card = new(.106f, .118f, .146f);
    private static readonly Color Green = new(.61f, .84f, .68f);
    private static readonly Color Error = new(1f, .59f, .52f);
    private static readonly Vector2 TopLeft = Vector2.up;

    private readonly PuzzleSettingsView view;
    private readonly HandTrackingController controller;
    private readonly RectTransform puzzlePage;
    private readonly RectTransform displayPage;
    private readonly RectTransform handPage;
    private readonly RectTransform cameraPage;
    private readonly Button puzzleTab, displayTab, handTab, toggle, reconnect, arrow, gestures;
    private readonly TMP_Dropdown camera, model, hand;
    private readonly TMP_Dropdown facing, resolution, cameraFps;
    private readonly TMP_Text facingLabel, resolutionLabel, cameraFpsLabel;
    private readonly TMP_Text previewStatus, previewDetails, previewPlaceholder;
    private readonly RectTransform previewFrame;
    private readonly RawImage previewImage;
    private readonly Button applyCamera, resetCamera, retryCamera;
    private readonly TMP_Text cameraTitle, cameraDetail, modelTitle, modelDetail, hint;
    private readonly GameObject handLabel;
    private readonly GameObject feedbackPanel;
    private readonly Image pauseIcon;
    private readonly Image backgroundPreview;
    private readonly RawImage backgroundPicture;
    private List<HandTrackingController.CameraOption> cameras;
    private List<Vector2Int> sizes = new();
    private int[] frameRates = System.Array.Empty<int>();
    private Vector2Int selectedSize;
    private int selectedFps;
    private string modeCamera;
    private bool modeRearCamera;
    private bool menuVisible;

    public PuzzleHandSettings(PuzzleSettingsView view, HandTrackingController controller)
    {
        this.view = view;
        this.controller = controller;
        view.Panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 706f);
        puzzlePage = Page("Puzzle Tab Content");
        displayPage = Page("Display Tab Content");
        handPage = Page("Hand Tracking Tab Content");
        cameraPage = Page("Camera Tab Content");
        var picture = view.PhotoButton.transform.parent;
        view.ClassicButton.transform.parent.SetParent(puzzlePage, false);
        picture.SetParent(puzzlePage, false);
        picture.Find("Display Label")?.gameObject.SetActive(false);
        Place((RectTransform)view.Preview.transform.parent, 24, 64, 382, 224);
        Place((RectTransform)view.PhotoButton.transform, 24, 306, 382, 50);
        Place((RectTransform)view.VideoButton.transform, 24, 368, 382, 50);
        view.ApplyButton.transform.SetParent(puzzlePage, false);
        view.Status.transform.SetParent(puzzlePage, false);
        Place(view.Status.rectTransform, 214, 632, 575, 50);
        view.Status.textWrappingMode = TextWrappingModes.Normal;
        Surface(view.Panel, "Settings Header Divider", 32, 85, 1016, 1, PuzzleSettingsView.SurfaceColor);
        puzzleTab = ButtonCopy(view.Panel, "Puzzle Tab", "Пазл", 484, 28, 124, 44, () => SelectTab(PageKind.Puzzle));
        displayTab = ButtonCopy(view.Panel, "Display Tab", "Экран", 616, 28, 128, 44, () => SelectTab(PageKind.Display));
        handTab = ButtonCopy(view.Panel, "Hand Tracking Tab", "Управление", 752, 28, 188, 44, () => SelectTab(PageKind.Hand));
        backgroundPreview = BuildDisplayPage(out backgroundPicture);

        var preferences = Surface(handPage, "Hand Tracking Preferences", 32, 100, 492, 347, Card);
        Label(preferences, "Управление рукой", 22, 22, 255, 31, 25, title: true);
        toggle = ButtonCopy(preferences, "Hand Tracking Toggle", "", 320, 18, 150, 44,
            () => controller.SetTrackingEnabled(!controller.TrackingEnabled));
        ButtonCopy(preferences, "Open Camera Settings", "Настроить камеру", 22, 101, 448, 49,
            () => SelectTab(PageKind.Camera));
        Label(preferences, "Модель", 22, 170, 270, 22, 17);
        model = Dropdown(preferences, "Hand Tracking Model", 22, 196, 266, "MediaPipe", "HaMeR");
        model.onValueChanged.AddListener(controller.SetModel);
        handLabel = Label(preferences, "Рука для HaMeR", 302, 170, 168, 22, 17).gameObject;
        hand = Dropdown(preferences, "HaMeR Hand", 302, 196, 168, "Правая", "Левая");
        hand.onValueChanged.AddListener(controller.SetHand);
        Label(preferences, "Вид указателя", 22, 254, 440, 22, 17);
        arrow = PointerChoice(preferences, "Plain Cursor", "Курсор Windows", 22, HandCursorIcon.Arrow, false);
        gestures = PointerChoice(preferences, "Gesture Cursor", "Жесты", 252, HandCursorIcon.Pinch, true);

        var connection = Surface(handPage, "Hand Tracking Diagnostics", 544, 100, 504, 347, Card);
        Label(connection, "Состояние", 22, 22, 280, 31, 25, title: true);
        reconnect = ButtonCopy(connection, "Reconnect Hand Tracking", "Повторить", 326, 18, 156, 44, controller.Reconnect);
        Label(connection, "Камера", 22, 83, 460, 21, 17);
        cameraTitle = Label(connection, "", 22, 109, 460, 28, 20);
        cameraDetail = Label(connection, "", 22, 141, 460, 43, 16, wrap: true);
        Label(connection, "Модель", 22, 178, 460, 21, 17);
        modelTitle = Label(connection, "", 22, 201, 460, 28, 20);
        modelDetail = Label(connection, "", 22, 229, 460, 43, 16, wrap: true);
        var feedback = Surface(connection, "Gesture Status", 22, 282, 460, 46, PuzzleSettingsView.SurfaceColor);
        feedbackPanel = feedback.gameObject;
        hint = Label(feedback, "", 13, 4, 434, 38, 16, wrap: true);
        pauseIcon = Icon(feedback, HandCursorIcon.Pause, 12, 5, 36);

        var guide = Surface(handPage, "Gesture Guide", 32, 464, 1016, 155, Card);
        Label(guide, "Жесты", 22, 8, 970, 27, 21, title: true);
        GuideItem(guide, 0, HandCursorIcon.Hover, "Наведение", "Перемещай ладонь");
        GuideItem(guide, 1, HandCursorIcon.Pinch, "Щипок", "Соедини большой и указательный");
        GuideItem(guide, 2, HandCursorIcon.Click, "Клик", "Разомкни пальцы после щипка");
        GuideItem(guide, 3, HandCursorIcon.DoubleClick, "Двойной клик", "Два коротких щипка");
        GuideItem(guide, 4, HandCursorIcon.Grab, "Захват", "Удерживай щипок и двигай рукой");
        GuideItem(guide, 5, HandCursorIcon.ScrollUp, "Прокрутка вверх", "Кулак, большой палец вверх");
        GuideItem(guide, 6, HandCursorIcon.ScrollDown, "Прокрутка вниз", "Кулак, большой палец вниз");
        GuideItem(guide, 7, HandCursorIcon.Pause, "Пауза", "Покажи V для паузы или возврата");

        var capture = Surface(cameraPage, "Camera Capture", 32, 100, 492, 519, Card);
        Label(capture, "Камера", 22, 22, 245, 32, 25, title: true);
        ButtonCopy(capture, "Back to Hand Tracking", "Назад", 326, 18, 144, 44,
            () => SelectTab(PageKind.Hand));
        Label(capture, "Источник", 22, 83, 448, 22, 17);
        camera = Dropdown(capture, "Hand Tracking Camera", 22, 110, 448);
        camera.onValueChanged.AddListener(index => controller.SetCamera(cameras[index].id));
        facingLabel = Label(capture, "Камера телефона", 22, 174, 448, 22, 17);
        facing = Dropdown(capture, "Android Camera Facing", 22, 201, 448, "Передняя", "Задняя");
        facing.onValueChanged.AddListener(controller.SetCameraFacing);
        resolutionLabel = Label(capture, "Разрешение", 22, 264, 268, 22, 17);
        resolution = Dropdown(capture, "Camera Resolution", 22, 291, 264);
        resolution.onValueChanged.AddListener(index => { selectedSize = sizes[index]; RefreshModeActions(); });
        cameraFpsLabel = Label(capture, "Частота кадров", 302, 264, 168, 22, 17);
        cameraFps = Dropdown(capture, "Camera Frame Rate", 302, 291, 168);
        cameraFps.onValueChanged.AddListener(index => { selectedFps = frameRates[index]; RefreshModeActions(); });
        resetCamera = ButtonCopy(capture, "Reset Camera Mode", "Вернуть авто", 22, 368, 176, 48, () =>
        {
            selectedSize = Vector2Int.zero;
            selectedFps = 0;
            RefreshCameraModes();
        });
        applyCamera = ButtonCopy(capture, "Apply Camera Mode", "Применить", 270, 368, 200, 48,
            () => controller.SetCameraMode(selectedSize, selectedFps));

        var live = Surface(cameraPage, "Camera Live Preview", 544, 100, 504, 519, Card);
        Label(live, "Предпросмотр", 22, 22, 282, 32, 25, title: true);
        retryCamera = ButtonCopy(live, "Retry Camera", "Повторить", 326, 18, 156, 44, controller.Reconnect);
        previewFrame = Surface(live, "Preview Frame", 22, 82, 460, 315, PuzzleSettingsView.PanelColor);
        previewPlaceholder = Label(previewFrame, "Нет изображения", 12, 132, 436, 50, 18);
        previewPlaceholder.alignment = TextAlignmentOptions.Center;
        previewImage = new GameObject("Camera Preview Image", typeof(RawImage)).GetComponent<RawImage>();
        previewImage.transform.SetParent(previewFrame, false);
        previewImage.raycastTarget = false;
        previewImage.enabled = false;
        previewStatus = Label(live, "", 22, 410, 460, 26, 19);
        previewDetails = Label(live, "", 22, 448, 460, 57, 16, wrap: true);

        controller.Changed += Refresh;
        controller.PreviewChanged += RefreshPreview;
        SelectTab(PageKind.Puzzle);
    }

    private Image BuildDisplayPage(out RawImage picture)
    {
        var window = Surface(displayPage, "Window Settings", 32, 100, 1016, 104, Card);
        Label(window, "Режим окна", 24, 27, 330, 50, 24, title: true);
        view.DisplayModeDropdown.transform.SetParent(window, false);
        Place((RectTransform)view.DisplayModeDropdown.transform, 387, 27, 604, 50);

        var colors = (RectTransform)view.CustomColorButton.transform.parent;
        colors.SetParent(displayPage, false);
        Place(colors, 32, 222, 1016, 357);
        colors.Find("Background Label")?.gameObject.SetActive(false);
        Label(colors, "Фон игрового поля", 24, 18, 968, 34, 25, title: true);
        var border = Surface(colors, "Background Color Preview Frame", 24, 67, 968, 171, PuzzleSettingsView.SurfaceColor);
        var preview = Surface(border, "Background Color Preview", 2, 2, 964, 167, view.ColorSample.color);
        var sampleFrame = Surface(preview, "Photo in Background Preview", 0, 0, 0, 0, PuzzleSettingsView.AccentColor);
        picture = new GameObject("Background Preview Photo", typeof(RawImage)).GetComponent<RawImage>();
        picture.transform.SetParent(sampleFrame, false);
        picture.raycastTarget = false;
        sampleFrame.gameObject.SetActive(false);
        for (var i = 0; i < view.PaletteButtons.Length; i++)
            Place((RectTransform)view.PaletteButtons[i].transform, 26 + i * 52, 278, 44, 44);
        Place((RectTransform)view.CustomColorButton.transform, 562, 275, 430, 50);
        return preview.GetComponent<Image>();
    }

    public void SetBackgroundPreview(Color color) => backgroundPreview.color = color;

    public void SetPicturePreview(Texture texture)
    {
        var frame = (RectTransform)backgroundPicture.transform.parent;
        frame.gameObject.SetActive(texture != null);
        backgroundPicture.texture = texture;
        if (texture == null) return;
        var scale = Mathf.Min(272f / texture.width, 132f / texture.height);
        var size = new Vector2(texture.width, texture.height) * scale;
        var frameSize = size + Vector2.one * 10f;
        Place(frame, (964f - frameSize.x) / 2f, (167f - frameSize.y) / 2f, frameSize.x, frameSize.y);
        Place(backgroundPicture.rectTransform, 5, 5, size.x, size.y);
    }

    private RectTransform Page(string name)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(view.Panel, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    private void SelectTab(PageKind page)
    {
        CloseDropdown();
        view.DisplayModeDropdown.Hide();
        view.PieceSizeDropdown.Hide();
        puzzlePage.gameObject.SetActive(page == PageKind.Puzzle);
        displayPage.gameObject.SetActive(page == PageKind.Display);
        handPage.gameObject.SetActive(page == PageKind.Hand);
        cameraPage.gameObject.SetActive(page == PageKind.Camera);
        if (page == PageKind.Camera) modeCamera = null;
        Style(puzzleTab, page == PageKind.Puzzle);
        Style(displayTab, page == PageKind.Display);
        Style(handTab, page == PageKind.Hand || page == PageKind.Camera);
        controller.SetPreviewVisible(menuVisible && page == PageKind.Camera);
        Refresh();
    }

    public void SetMenuVisible(bool visible)
    {
        menuVisible = visible;
        controller.SetPreviewVisible(visible && cameraPage.gameObject.activeSelf);
    }

    private RectTransform Surface(Transform parent, string name, float x, float y, float width, float height,
        Color color)
    {
        var image = new GameObject(name, typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.sprite = ((Image)view.ExitButton.targetGraphic).sprite;
        image.type = Image.Type.Sliced;
        image.color = color;
        image.raycastTarget = false;
        Place(image.rectTransform, x, y, width, height);
        return image.rectTransform;
    }

    private Button ButtonCopy(Transform parent, string name, string text, float x, float y, float width, float height,
        UnityEngine.Events.UnityAction clicked)
    {
        var button = Object.Instantiate(view.ExitButton, parent);
        button.name = name;
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(clicked);
        button.GetComponentInChildren<TMP_Text>().text = text;
        Place((RectTransform)button.transform, x, y, width, height);
        return button;
    }

    private Button PointerChoice(Transform parent, string name, string text, float x, HandCursorIcon kind, bool show)
    {
        var button = ButtonCopy(parent, name, text, x, 282, 218, 49, () => controller.SetGestureCursor(show));
        Icon(button.transform, kind, 9, 6, 37);
        var label = button.GetComponentInChildren<TMP_Text>();
        UpperLine(label, TextAlignmentOptions.MidlineLeft);
        label.rectTransform.offsetMin = new Vector2(50, 4);
        label.fontSize = 17;
        return button;
    }

    private TMP_Dropdown Dropdown(Transform parent, string name, float x, float y, float width, params string[] labels)
    {
        var dropdown = Object.Instantiate(view.DisplayModeDropdown, parent);
        dropdown.name = name;
        dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
        dropdown.ClearOptions();
        dropdown.AddOptions(new List<string>(labels));
        dropdown.captionText.rectTransform.offsetMin = new Vector2(12, 6);
        dropdown.captionText.rectTransform.offsetMax = new Vector2(-32, -6);
        Place((RectTransform)dropdown.transform, x, y, width, 47);
        return dropdown;
    }

    private TMP_Text Label(Transform parent, string text, float x, float y, float width, float height, float fontSize,
        bool title = false, bool wrap = false)
    {
        var label = new GameObject("Label", typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        label.transform.SetParent(parent, false);
        label.font = view.Status.font;
        label.fontSize = fontSize;
        label.fontStyle = title ? FontStyles.Bold : FontStyles.Normal;
        label.color = title ? PuzzleSettingsView.TextColor : PuzzleSettingsView.MutedColor;
        label.text = text;
        label.raycastTarget = false;
        UpperLine(label, TextAlignmentOptions.MidlineLeft);
        if (wrap) label.textWrappingMode = TextWrappingModes.Normal;
        Place(label.rectTransform, x, y, width, height);
        return label;
    }

    private static Image Icon(Transform parent, HandCursorIcon kind, float x, float y, float size)
    {
        var image = new GameObject(kind.ToString(), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.sprite = HandCursorView.SpriteFor(kind);
        image.preserveAspect = true;
        image.raycastTarget = false;
        Place(image.rectTransform, x, y, size, size);
        return image;
    }

    private void GuideItem(Transform parent, int index, HandCursorIcon kind, string title, string description)
    {
        var x = 22f + index % 4 * 247;
        var y = 38f + index / 4 * 55;
        Icon(parent, kind, x, y + 2, 39);
        Label(parent, title, x + 45, y, 193, 21, 16, title: true);
        Label(parent, description, x + 45, y + 21, 189, 31, 13, wrap: true);
    }

    private void Refresh()
    {
        if (cameraPage.gameObject.activeSelf)
        {
            RefreshCameraPage();
            return;
        }
        if (!handPage.gameObject.activeSelf) return;
        var enabled = controller.TrackingEnabled;
        toggle.GetComponentInChildren<TMP_Text>().text = enabled ? "Включено" : "Выключено";
        Style(toggle, enabled);
        Style(arrow, !controller.GestureCursor);
        Style(gestures, controller.GestureCursor);
        reconnect.interactable = enabled;
        model.SetValueWithoutNotify(controller.Model);
        var hamer = controller.Model == 1;
        handLabel.SetActive(hamer);
        hand.gameObject.SetActive(hamer);
        hand.SetValueWithoutNotify(controller.Hand);

        var diagnostics = controller.Diagnostics;
        var cameraError = !string.IsNullOrEmpty(diagnostics.cameraError);
        cameraTitle.text = !enabled ? "Выключена" : cameraError ? "Не подключена" :
            diagnostics.cameraReady ? diagnostics.cameraName :
            string.IsNullOrEmpty(diagnostics.cameraStage) ? "Подключение камеры…" : diagnostics.cameraStage;
        cameraTitle.color = HealthColor(diagnostics.cameraReady, cameraError);
        cameraDetail.text = cameraError ? diagnostics.cameraError : CameraDetails(diagnostics);
        cameraDetail.color = cameraError ? Error : PuzzleSettingsView.MutedColor;
        var modelError = !string.IsNullOrEmpty(diagnostics.modelError);
        var modelName = hamer ? "HaMeR" : "MediaPipe";
        modelTitle.text = !enabled ? modelName + " · выключена" :
            modelName + (modelError ? " · ошибка" : diagnostics.modelReady ? " · готова" : " · загрузка");
        modelTitle.color = HealthColor(diagnostics.modelReady, modelError);
        modelDetail.text = !enabled ? "" : modelError ? diagnostics.modelError :
            diagnostics.modelReady ? (diagnostics.modelFps > 0 ? diagnostics.modelFps + " распознаваний/с" : "") :
            controller.ModelStage;
        modelDetail.color = modelError ? Error : PuzzleSettingsView.MutedColor;
        pauseIcon.enabled = controller.GesturePaused;
        Place(hint.rectTransform, controller.GesturePaused ? 58 : 13, 4,
            controller.GesturePaused ? 389 : 434, 38);
        hint.text = Guidance(enabled, diagnostics, cameraError || modelError);
        feedbackPanel.SetActive(!string.IsNullOrEmpty(hint.text));
        hint.color = controller.StatusIsError ? Error : PuzzleSettingsView.TextColor;
    }

    private void RefreshCameraPage()
    {
        RefreshCameras();
        var phone = controller.CameraId == "phone";
        if (modeCamera != controller.CameraId || modeRearCamera != controller.RearCamera)
        {
            modeCamera = controller.CameraId;
            modeRearCamera = controller.RearCamera;
            selectedSize = controller.CameraSize;
            selectedFps = controller.RequestedCameraFps;
        }
        facingLabel.gameObject.SetActive(phone);
        facing.gameObject.SetActive(phone);
        facing.SetValueWithoutNotify(controller.RearCamera ? 1 : 0);
        var offset = phone ? 0 : 90;
        Place(resolutionLabel.rectTransform, 22, 264 - offset, 268, 22);
        Place(cameraFpsLabel.rectTransform, 302, 264 - offset, 168, 22);
        Place((RectTransform)resolution.transform, 22, 291 - offset, 264, 47);
        Place((RectTransform)cameraFps.transform, 302, 291 - offset, 168, 47);
        Place((RectTransform)resetCamera.transform, 22, 368 - offset, 176, 48);
        Place((RectTransform)applyCamera.transform, 270, 368 - offset, 200, 48);
        RefreshCameraModes();

        var state = controller.Diagnostics;
        var enabled = controller.TrackingEnabled;
        var error = state.cameraError;
        if (!state.cameraReady && string.IsNullOrEmpty(error) && controller.StatusIsError && string.IsNullOrEmpty(state.modelError))
            error = controller.Status;
        var failed = !string.IsNullOrEmpty(error);
        retryCamera.interactable = enabled;
        previewStatus.text = !enabled ? "Камера выключена" : failed ? "Не удалось подключить камеру" :
            state.cameraReady ? CameraDetails(state) : "Подключение…";
        previewStatus.color = HealthColor(state.cameraReady, failed);
        previewDetails.text = !enabled ? "Включите управление рукой, чтобы увидеть изображение." :
            failed ? error : state.cameraReady ? state.cameraNotice ?? "" : state.cameraStage ?? "";
    }

    private void RefreshCameraModes()
    {
        var phone = controller.CameraId == "phone";
        var options = new List<Vector2Int> { Vector2Int.zero };
        var state = controller.Diagnostics;
        if (state.cameraModes != null)
            foreach (var mode in state.cameraModes)
                options.Add(new Vector2Int(mode.width, mode.height));
        else if (!phone)
            options.AddRange(new[] { new Vector2Int(1280, 720), new Vector2Int(1920, 1080), new Vector2Int(640, 480) });
        if (!phone && state.cameraWidth > 0 && state.cameraHeight > 0)
            options.Add(new Vector2Int(state.cameraWidth, state.cameraHeight));
        options.Add(controller.CameraSize);
        options.Add(selectedSize);
        var available = options.Distinct().ToList();
        if (!sizes.SequenceEqual(available))
        {
            resolution.Hide();
            sizes = available;
            resolution.ClearOptions();
            resolution.AddOptions(sizes.ConvertAll(size => size == Vector2Int.zero ? "Авто" : $"{size.x} × {size.y}"));
        }
        resolution.SetValueWithoutNotify(sizes.IndexOf(selectedSize));
        var rates = phone ? new[] { 0, 30, 60 } : new[] { 0, 15, 24, 30, 60 };
        if (!frameRates.SequenceEqual(rates))
        {
            cameraFps.Hide();
            frameRates = rates;
            cameraFps.ClearOptions();
            cameraFps.AddOptions(rates.Select(fps => fps == 0 ? "Авто" : $"{fps} FPS").ToList());
        }
        cameraFps.SetValueWithoutNotify(System.Array.IndexOf(frameRates, selectedFps));
        RefreshModeActions();
    }

    private void RefreshModeActions()
    {
        var changed = selectedSize != controller.CameraSize || selectedFps != controller.RequestedCameraFps;
        applyCamera.interactable = changed;
        Style(applyCamera, changed);
        resetCamera.interactable = selectedSize != Vector2Int.zero || selectedFps != 0;
    }

    private void RefreshPreview()
    {
        if (previewImage == null) return;
        var texture = controller.CameraPreview;
        previewPlaceholder.gameObject.SetActive(texture == null);
        previewImage.texture = texture;
        previewImage.enabled = texture != null;
        if (texture == null) return;
        var area = previewFrame.rect.size;
        var scale = Mathf.Min(area.x / texture.width, area.y / texture.height);
        var size = new Vector2(texture.width, texture.height) * scale;
        var padding = (area - size) * .5f;
        Place(previewImage.rectTransform, padding.x, padding.y, size.x, size.y);
    }

    private string Guidance(bool enabled, HandTrackingController.Message state, bool hasDetails)
    {
        if (!enabled || hasDetails) return "";
        if (controller.GesturePaused) return "Пауза. Покажи V, чтобы продолжить.";
        if (controller.StatusIsError) return controller.Status;
        if (!state.cameraReady || !state.modelReady) return "";
        return string.IsNullOrEmpty(controller.Status) ? "Покажи кисть в кадре" : controller.Status;
    }

    private static string CameraDetails(HandTrackingController.Message state)
    {
        if (!state.cameraReady || state.cameraWidth <= 0 || state.cameraHeight <= 0) return "";
        var size = $"{state.cameraWidth} × {state.cameraHeight}";
        return state.cameraFps > 0 ? size + $"  ·  {state.cameraFps} кадров/с" : size;
    }

    private void RefreshCameras()
    {
        var choices = controller.CameraOptions();
        if (!SameCameras(choices))
        {
            camera.Hide();
            cameras = choices;
            camera.ClearOptions();
            camera.AddOptions(cameras.ConvertAll(option => option.name));
        }
        camera.SetValueWithoutNotify(cameras.FindIndex(option => option.id == controller.CameraId));
    }

    private bool SameCameras(List<HandTrackingController.CameraOption> choices)
    {
        if (cameras == null || cameras.Count != choices.Count) return false;
        for (var i = 0; i < choices.Count; i++)
            if (cameras[i].id != choices[i].id || cameras[i].name != choices[i].name) return false;
        return true;
    }

    private bool CloseDropdown() => CloseIfExpanded(camera) || CloseIfExpanded(model) || CloseIfExpanded(hand) ||
        CloseIfExpanded(facing) || CloseIfExpanded(resolution) || CloseIfExpanded(cameraFps);

    public bool CloseTransient()
    {
        if (CloseDropdown()) return true;
        if (!cameraPage.gameObject.activeSelf) return false;
        SelectTab(PageKind.Hand);
        return true;
    }

    private static bool CloseIfExpanded(TMP_Dropdown dropdown)
    {
        if (!dropdown.IsExpanded) return false;
        dropdown.Hide();
        return true;
    }

    private static Color HealthColor(bool ready, bool failed) =>
        failed ? Error : ready ? Green : PuzzleSettingsView.TextColor;

    private static void Style(Button button, bool selected)
    {
        button.targetGraphic.color = selected ? PuzzleSettingsView.AccentColor : PuzzleSettingsView.SurfaceColor;
        button.GetComponentInChildren<TMP_Text>().color =
            selected ? PuzzleSettingsView.PanelColor : PuzzleSettingsView.TextColor;
    }

    private static void UpperLine(TMP_Text label, TextAlignmentOptions alignment)
    {
        label.alignment = alignment;
        label.overflowMode = TextOverflowModes.Truncate;
        label.textWrappingMode = TextWrappingModes.NoWrap;
    }

    private static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = TopLeft;
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }
}
