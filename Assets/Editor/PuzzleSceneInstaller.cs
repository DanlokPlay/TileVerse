#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;
using UnityEngine.Video;
using Object = UnityEngine.Object;

internal static class PuzzleSceneInstaller
{
    private const string ScenePath = "Assets/Scenes/SampleScene.unity";
    private static readonly Color Panel = PuzzleSettingsView.PanelColor;
    private static readonly Color Surface = PuzzleSettingsView.SurfaceColor;
    private static readonly Color Ink = PuzzleSettingsView.TextColor;
    private static readonly Color Muted = PuzzleSettingsView.MutedColor;
    private static readonly Color Accent = PuzzleSettingsView.AccentColor;
    private static readonly Color Card = new(0.11f, 0.122f, 0.145f);
    private static TMP_FontAsset font;
    private static Sprite rounded;
    private static bool importingResources;

    [MenuItem("Tools/TileVerse/Build editable puzzle gallery scene")]
    public static void InstallCurrentScene()
    {
        if (!PrepareResources())
        {
            EditorApplication.delayCall += InstallCurrentScene;
            return;
        }
        EnsureFont();
        PrepareDefaultPhoto();
        if (SceneManager.GetActiveScene().path != ScenePath)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var controller = Object.FindAnyObjectByType<PuzzleGameController>();
        if (controller == null) throw new System.InvalidOperationException("Puzzle controller is missing.");
        var entries = controller.CopyConfiguredMedia();
        controller.ConfigurePiecePresentation(PuzzleGameController.DefaultSidePieceScale);
        var defaultMedia = PuzzleMediaEntry.LoadDefault();
        if (defaultMedia == null || defaultMedia.VideoClip == null)
            throw new System.InvalidOperationException("The default ispu_1 photo/video pair is missing.");
        entries.RemoveAll(entry => entry.DisplayName == "Горы" || entry.DisplayName == "Поляна" || entry.Image == defaultMedia.Image);
        entries.Insert(0, defaultMedia);
        var scene = SceneManager.GetActiveScene();
        Directory.CreateDirectory("Temp");
        EditorSceneManager.SaveScene(scene, "Temp/TileVerse-before-clean-menu.unity", true);

        foreach (var canvas in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include))
            Object.DestroyImmediate(canvas.gameObject);

        var game = CreateCanvas("Gameplay Canvas", 0);
        var root = (RectTransform)game.transform;
        var background = CreateImage("Background", root, Color.black);
        Stretch(background.rectTransform);
        var left = CreateRect("Left Pieces Area", root);
        var right = CreateRect("Right Pieces Area", root);
        var stage = CreateRect("Board Stage", root);
        Center(stage, new Vector2(1000f, 700f));
        var content = CreateRect("Picture Content", stage);
        content.gameObject.AddComponent<RectMask2D>();
        var guide = CreateRawImage("Puzzle Guide", content, false);
        Stretch(guide.rectTransform);
        guide.color = new Color(1f, 1f, 1f, 0.14f);

        var presentation = CreateRect("Completion Video Presentation", content);
        Stretch(presentation);
        var matte = CreateImage("Video Matte", presentation, Color.black);
        Stretch(matte.rectTransform);
        var overlay = CreateRawImage("Completion Video Overlay", presentation, false);
        Stretch(overlay.rectTransform);
        var overlayGroup = presentation.gameObject.AddComponent<CanvasGroup>();
        overlayGroup.alpha = 0f;
        overlay.enabled = false;
        var message = Rounded("Completion Message", content, new Color(0.04f, 0.05f, 0.06f, 0.94f));
        message.rectTransform.anchorMin = Vector2.zero;
        message.rectTransform.anchorMax = new Vector2(1f, 0f);
        message.rectTransform.pivot = new Vector2(0.5f, 0f);
        message.rectTransform.anchoredPosition = new Vector2(0f, 12f);
        message.rectTransform.sizeDelta = new Vector2(-24f, 60f);
        var status = Text("Completion Status", message.transform, "", 18f);
        Stretch(status.rectTransform, 8f);
        status.textWrappingMode = TextWrappingModes.Normal;
        message.gameObject.SetActive(false);

        var frameImage = CreateImage("Painting Frame", stage, Color.white);
        frameImage.sprite = LoadMasterFrame();
        frameImage.type = Image.Type.Tiled;
        frameImage.fillCenter = false;
        var ornament = GetOrAdd<PuzzleOrnateFrameView>(controller.gameObject);
        ornament.Configure(frameImage);
        var frame = GetOrAdd<PuzzleFrameView>(controller.gameObject);
        frame.Configure(stage, content, ornament);
        var layout = GetOrAdd<PuzzleBoardLayout>(controller.gameObject);
        layout.Configure(root, stage, left, right, frame);
        var pieces = CreateRect("Pieces Layer", root);
        Stretch(pieces);

        var playerObject = controller.transform.Find("Completion Video Player")?.gameObject;
        if (playerObject == null)
        {
            playerObject = new GameObject("Completion Video Player");
            playerObject.transform.SetParent(controller.transform, false);
        }
        var player = GetOrAdd<VideoPlayer>(playerObject);
        var audio = GetOrAdd<AudioSource>(playerObject);
        player.playOnAwake = false; audio.playOnAwake = false; audio.spatialBlend = 0f;
        var completion = GetOrAdd<PuzzleCompletionVideo>(controller.gameObject);
        completion.Configure(player, audio, overlay, overlayGroup, status, message.gameObject);

        var settingsCanvas = CreateCanvas("Settings Canvas", 20);
        var settings = GetOrAdd<PuzzleSettingsView>(controller.gameObject);
        BuildSettings(settings, settingsCanvas);
        var theme = GetOrAdd<PuzzleThemeView>(controller.gameObject);
        theme.Configure(background);
        controller.ConfigureScene(game, root, pieces, guide.rectTransform, guide, left, right, layout, frame, completion, theme, settings, entries);
        var preview = entries.Count > 0 ? entries[0].Image : null;
        var aspect = preview != null ? preview.width / (float)preview.height : 1.5f;
        var size = new Vector2(850f, 850f / aspect);
        if (size.y > 760f) size = new Vector2(760f * aspect, 760f);
        frame.Apply(PuzzleFrameStyle.Default, size);
        guide.texture = preview;
        settings.SetPending(4, 4, PuzzlePieceMode.Classic, Color.black);
        settings.SetGameplayPreferences(controller.PreviewEnabled, controller.LockPlacedPieces, controller.PieceSizeMode);
        settings.RefreshMedia(entries.Count > 0 ? entries[0] : null);
        settings.Fit();
        settings.Canvas.gameObject.SetActive(false);

        EditorUtility.SetDirty(controller);
        EditorUtility.SetDirty(settings);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Selection.activeGameObject = controller.gameObject;
        Debug.Log("TileVerse: clean frame and compact TMP settings saved.");
    }

    private static void BuildSettings(PuzzleSettingsView view, Canvas canvas)
    {
        view.ConfigureScale(PuzzleSettingsView.DefaultMenuScale);
        view.Canvas = canvas;
        var root = (RectTransform)canvas.transform;
        var dim = CreateImage("Dimmer", root, new Color(0.015f, 0.02f, 0.03f, 0.78f), true);
        Stretch(dim.rectTransform);
        var panel = Rounded("Settings Panel", root, Panel, true);
        Center(panel.rectTransform, new Vector2(1080f, 790f));
        AddShadow(panel);
        view.Panel = panel.rectTransform;
        var title = Text("Title", panel.transform, "Настройки", 34f, TextAlignmentOptions.MidlineLeft);
        title.fontStyle = FontStyles.Bold;
        Top(title.rectTransform, 28f, 44f, 950f, -33f);
        view.CloseButton = Button("Close", panel.transform, "×", Surface);
        Top((RectTransform)view.CloseButton.transform, 28f, 44f, 44f, 484f);

        var mediaCard = Rounded("Picture Settings", panel.transform, Card);
        Top(mediaCard.rectTransform, 100f, 474f, 430f, -293f);
        SectionTitle("Picture Title", mediaCard.transform, "Картина", 382f);
        var previewArea = Rounded("Photo Preview Area", mediaCard.transform, new Color(0.065f, 0.073f, 0.089f));
        Top(previewArea.rectTransform, 64f, 176f, 382f);
        view.Preview = CreateRawImage("Photo Preview", previewArea.transform, false);
        Center(view.Preview.rectTransform, new Vector2(382f, 176f));
        view.PhotoButton = MediaButton("Choose Photo", mediaCard.transform, "Фото: выбрать");
        Top((RectTransform)view.PhotoButton.transform, 256f, 48f, 382f);
        view.ImageName = view.PhotoButton.GetComponentInChildren<TMP_Text>();
        view.VideoButton = MediaButton("Choose Video", mediaCard.transform, "Видео: выбрать");
        Top((RectTransform)view.VideoButton.transform, 316f, 48f, 382f);
        view.VideoName = view.VideoButton.GetComponentInChildren<TMP_Text>();
        FieldLabel("Display Label", mediaCard.transform, "Отображение", 382f, 382f);
        view.DisplayModeDropdown = ChoiceDropdown("Display Mode", mediaCard.transform, PuzzleDisplaySettings.Labels);
        Top((RectTransform)view.DisplayModeDropdown.transform, 410f, 44f, 382f);

        var puzzleCard = Rounded("Puzzle Settings", panel.transform, Card);
        Top(puzzleCard.rectTransform, 100f, 474f, 562f, 227f);
        SectionTitle("Puzzle Title", puzzleCard.transform, "Пазл", 514f);
        var countBadge = Rounded("Piece Count Badge", puzzleCard.transform, new Color(Accent.r, Accent.g, Accent.b, 0.1f));
        Top(countBadge.rectTransform, 20f, 32f, 180f, 167f);
        view.Count = Text("Piece Count", countBadge.transform, "Всего деталей: 16", 16f);
        Stretch(view.Count.rectTransform);
        view.Count.margin = new Vector4(10f, 2f, 10f, 2f);
        view.Count.color = Accent;
        FieldLabel("Form Label", puzzleCard.transform, "Форма деталей", 64f, 514f);
        view.ClassicButton = Button("Classic Form", puzzleCard.transform, "Пазлы", Surface);
        Top((RectTransform)view.ClassicButton.transform, 94f, 48f, 251f, -131.5f);
        view.TilesButton = Button("Tile Form", puzzleCard.transform, "Плитки", Surface);
        Top((RectTransform)view.TilesButton.transform, 94f, 48f, 251f, 131.5f);
        FieldLabel("Columns Label", puzzleCard.transform, "Столбцы", 166f, 251f, -131.5f);
        FieldLabel("Rows Label", puzzleCard.transform, "Строки", 166f, 251f, 131.5f);
        view.ColumnsMinus = Button("Columns Minus", puzzleCard.transform, "−", Surface);
        view.ColumnsPlus = Button("Columns Plus", puzzleCard.transform, "+", Surface);
        view.RowsMinus = Button("Rows Minus", puzzleCard.transform, "−", Surface);
        view.RowsPlus = Button("Rows Plus", puzzleCard.transform, "+", Surface);
        Top((RectTransform)view.ColumnsMinus.transform, 198f, 48f, 48f, -233f);
        Top((RectTransform)view.ColumnsPlus.transform, 198f, 48f, 48f, -30f);
        Top((RectTransform)view.RowsMinus.transform, 198f, 48f, 48f, 30f);
        Top((RectTransform)view.RowsPlus.transform, 198f, 48f, 48f, 233f);
        view.ColumnsInput = Input("Columns Input", puzzleCard.transform, true);
        view.RowsInput = Input("Rows Input", puzzleCard.transform, true);
        Top((RectTransform)view.ColumnsInput.transform, 198f, 48f, 131f, -131.5f);
        Top((RectTransform)view.RowsInput.transform, 198f, 48f, 131f, 131.5f);
        FieldLabel("Piece Size Label", puzzleCard.transform, "Размер деталей", 290f, 150f, -182f);
        view.PieceSizeDropdown = ChoiceDropdown("Piece Size", puzzleCard.transform, PuzzleSettingsView.PieceSizeLabels);
        Top((RectTransform)view.PieceSizeDropdown.transform, 280f, 46f, 348f, 83f);
        view.PreviewToggle = Checkbox("Preview Toggle", puzzleCard.transform, "Предосмотр");
        Top((RectTransform)view.PreviewToggle.transform, 348f, 46f, 514f);
        view.LockPlacedToggle = Checkbox("Placement Lock Toggle", puzzleCard.transform, "Закреплять в рамке");
        Top((RectTransform)view.LockPlacedToggle.transform, 408f, 46f, 514f);

        var backgroundCard = Rounded("Background Settings", panel.transform, Card);
        Top(backgroundCard.rectTransform, 594f, 100f, 1016f);
        FieldLabel("Background Label", backgroundCard.transform, "Фон", 14f, 968f);
        var hex = new[] { "#000000", "#20232A", "#354759", "#263D35", "#879B88", "#C3B394", "#EAE3D6", "#FFFFFF", "#A87680", "#8C83A4" };
        view.PaletteButtons = new Button[hex.Length];
        view.PaletteMarkers = new Image[hex.Length];
        view.PaletteColors = new Color[hex.Length];
        for (var i = 0; i < hex.Length; i++)
        {
            ColorUtility.TryParseHtmlString(hex[i], out var color);
            view.PaletteColors[i] = color;
            var button = Button("Palette " + hex[i], backgroundCard.transform, "", Color.clear);
            Top((RectTransform)button.transform, 44f, 44f, 44f, -464f + i * 52f);
            var edge = Circle("Swatch Edge", button.transform, new Color(0.31f, 0.34f, 0.39f));
            Center(edge.rectTransform, Vector2.one * 42f);
            var marker = Circle("Selection", button.transform, Accent);
            Center(marker.rectTransform, Vector2.one * 48f);
            var swatch = Circle("Swatch", button.transform, color);
            Center(swatch.rectTransform, Vector2.one * 38f);
            button.targetGraphic = swatch;
            view.PaletteButtons[i] = button;
            view.PaletteMarkers[i] = marker;
        }
        view.CustomColorButton = Button("Custom Color", backgroundCard.transform, "Свой цвет", Surface);
        Top((RectTransform)view.CustomColorButton.transform, 40f, 50f, 430f, 269f);
        var customLabel = view.CustomColorButton.GetComponentInChildren<TMP_Text>();
        PadLabel(customLabel, TextAlignmentOptions.MidlineLeft, 18f);
        customLabel.rectTransform.offsetMax = new Vector2(-218f, -8f);
        view.ColorHex = Text("Current Hex", view.CustomColorButton.transform, "#000000", 17f, TextAlignmentOptions.MidlineRight);
        Center(view.ColorHex.rectTransform, new Vector2(126f, 32f));
        view.ColorHex.rectTransform.anchoredPosition = new Vector2(88f, 0f);
        view.ColorHex.color = Muted;
        var sampleEdge = Circle("Current Color Edge", view.CustomColorButton.transform, new Color(0.4f, 0.43f, 0.48f));
        Center(sampleEdge.rectTransform, Vector2.one * 30f);
        sampleEdge.rectTransform.anchoredPosition = new Vector2(181f, 0f);
        view.ColorSample = Circle("Current Color", view.CustomColorButton.transform, Color.black);
        Center(view.ColorSample.rectTransform, Vector2.one * 26f);
        view.ColorSample.rectTransform.anchoredPosition = new Vector2(181f, 0f);

        view.Status = Text("Status", panel.transform, "", 14f, TextAlignmentOptions.MidlineLeft);
        Top(view.Status.rectTransform, 697f, 18f, 1016f);
        view.Status.gameObject.SetActive(false);
        view.ExitButton = Button("Exit Application", panel.transform, "Выход", Surface);
        view.ExitButton.GetComponentInChildren<TMP_Text>().color = new Color(0.82f, 0.85f, 0.89f);
        Bottom((RectTransform)view.ExitButton.transform, 24f, 50f, 160f, -428f);
        view.ApplyButton = Button("Apply", panel.transform, "Применить", Accent);
        view.ApplyButton.GetComponentInChildren<TMP_Text>().color = new Color(0.12f, 0.1f, 0.07f);
        Bottom((RectTransform)view.ApplyButton.transform, 24f, 50f, 240f, 388f);

        var confirmation = CreateImage("Reset Confirmation Dialog", root, new Color(0.015f, 0.02f, 0.03f, 0.82f), true);
        Stretch(confirmation.rectTransform);
        view.Confirmation = confirmation.gameObject;
        var confirmPanel = Rounded("Confirmation Panel", confirmation.transform, Panel, true);
        Center(confirmPanel.rectTransform, new Vector2(560f, 280f));
        AddShadow(confirmPanel);
        view.ConfirmationPanel = confirmPanel.rectTransform;
        var question = Text("Question", confirmPanel.transform, "Начать заново?", 28f, TextAlignmentOptions.MidlineLeft);
        question.fontStyle = FontStyles.Bold;
        Top(question.rectTransform, 30f, 40f, 496f);
        var explanation = Text("Explanation", confirmPanel.transform, "Новые настройки сбросят текущую сборку.", 19f, TextAlignmentOptions.MidlineLeft);
        explanation.color = Muted;
        explanation.textWrappingMode = TextWrappingModes.Normal;
        Top(explanation.rectTransform, 92f, 66f, 496f);
        view.CancelButton = Button("Cancel Reset", confirmPanel.transform, "Отмена", Surface);
        Bottom((RectTransform)view.CancelButton.transform, 30f, 50f, 238f, -129f);
        view.ConfirmButton = Button("Confirm Reset", confirmPanel.transform, "Начать заново", Accent);
        view.ConfirmButton.GetComponentInChildren<TMP_Text>().color = new Color(0.12f, 0.1f, 0.07f);
        Bottom((RectTransform)view.ConfirmButton.transform, 30f, 50f, 238f, 129f);
        confirmation.gameObject.SetActive(false);
        view.ColorPicker = BuildPicker(root);
    }

    private static void SectionTitle(string name, Transform parent, string value, float width)
    {
        var title = Text(name, parent, value, 22f, TextAlignmentOptions.MidlineLeft);
        title.fontStyle = FontStyles.Bold;
        Top(title.rectTransform, 20f, 32f, width);
    }

    private static void FieldLabel(string name, Transform parent, string value, float top, float width, float x = 0f)
    {
        var label = Text(name, parent, value, 17f, TextAlignmentOptions.MidlineLeft);
        label.color = Muted;
        Top(label.rectTransform, top, 22f, width, x);
    }

    private static Button MediaButton(string name, Transform parent, string value)
    {
        var button = Button(name, parent, value, Surface);
        var label = button.GetComponentInChildren<TMP_Text>();
        PadLabel(label, TextAlignmentOptions.MidlineLeft, 18f);
        label.overflowMode = TextOverflowModes.Truncate;
        label.rectTransform.offsetMax = new Vector2(-50f, -8f);
        var more = Text("Browse", button.transform, "…", 24f);
        more.color = Muted;
        more.rectTransform.anchorMin = more.rectTransform.anchorMax = new Vector2(1f, 0.5f);
        more.rectTransform.sizeDelta = new Vector2(30f, 34f);
        more.rectTransform.anchoredPosition = new Vector2(-25f, 0f);
        return button;
    }

    private static PuzzleColorPicker BuildPicker(RectTransform root)
    {
        var dim = CreateImage("Color Picker", root, new Color(0f, 0f, 0f, 0.74f), true);
        Stretch(dim.rectTransform);
        var picker = dim.gameObject.AddComponent<PuzzleColorPicker>();
        var panel = Rounded("Color Panel", dim.transform, Panel, true);
        Center(panel.rectTransform, new Vector2(380f, 476f));
        AddShadow(panel);
        picker.Panel = panel.rectTransform;
        var title = Text("Title", panel.transform, "Цвет фона", 24f, TextAlignmentOptions.MidlineLeft);
        title.fontStyle = FontStyles.Bold; Top(title.rectTransform, 24f, 36f, 264f, -26f);
        picker.CloseButton = Button("Close Picker", panel.transform, "×", Surface);
        Top((RectTransform)picker.CloseButton.transform, 22f, 34f, 34f, 141f);
        picker.SaturationValue = CreateRawImage("Saturation Value", panel.transform, true);
        Top(picker.SaturationValue.rectTransform, 78f, 206f, 316f);
        var svSurface = picker.SaturationValue.gameObject.AddComponent<PuzzleColorSurface>();
        svSurface.Picker = picker;
        var cursor = Rounded("Color Cursor", picker.SaturationValue.transform, Color.white);
        Center(cursor.rectTransform, Vector2.one * 16f);
        cursor.fillCenter = false; cursor.pixelsPerUnitMultiplier = 4f;
        picker.ColorCursor = cursor.rectTransform;
        picker.HueBar = CreateRawImage("Hue", panel.transform, true);
        Top(picker.HueBar.rectTransform, 304f, 18f, 316f);
        var hueSurface = picker.HueBar.gameObject.AddComponent<PuzzleColorSurface>();
        hueSurface.Picker = picker; hueSurface.IsHue = true;
        var hueCursor = CreateImage("Hue Cursor", picker.HueBar.transform, Color.white);
        Center(hueCursor.rectTransform, new Vector2(3f, 26f));
        picker.HueCursor = hueCursor.rectTransform;
        picker.Preview = Rounded("Color Preview", panel.transform, Color.black);
        Top(picker.Preview.rectTransform, 344f, 42f, 42f, -137f);
        picker.HexInput = Input("Hex Input", panel.transform, false);
        Top((RectTransform)picker.HexInput.transform, 344f, 42f, 258f, 29f);
        picker.HexInput.characterLimit = 7;
        picker.HexInput.text = "#000000";
        picker.Error = Text("Error", panel.transform, "", 12f);
        picker.Error.color = new Color(1f, 0.54f, 0.47f);
        Top(picker.Error.rectTransform, 394f, 16f, 316f);
        picker.Error.gameObject.SetActive(false);
        picker.DoneButton = Button("Done", panel.transform, "Готово", Accent);
        picker.DoneButton.GetComponentInChildren<TMP_Text>().color = new Color(0.12f, 0.10f, 0.07f);
        Bottom((RectTransform)picker.DoneButton.transform, 22f, 42f, 316f);
        dim.gameObject.SetActive(false);
        return picker;
    }

    public static bool PrepareResources()
    {
        if (Resources.Load<TMP_Settings>("TMP Settings") != null &&
            AssetDatabase.LoadAssetAtPath<Font>("Assets/TextMesh Pro/Fonts/LiberationSans.ttf") != null) return true;
        if (!importingResources)
        {
            importingResources = true;
            var packages = Directory.GetDirectories("Library/PackageCache", "com.unity.ugui@*");
            UnityEditor.AssetPackage.Package.Import(Path.Combine(packages[0], "Package Resources/TMP Essential Resources.unitypackage"), false);
        }
        return false;
    }

    private static void EnsureFont()
    {
        const string assetPath = "Assets/Art/UI/GallerySans.asset";
        font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(assetPath);
        if (font == null)
        {
            var source = AssetDatabase.LoadAssetAtPath<Font>("Assets/TextMesh Pro/Fonts/LiberationSans.ttf");
            font = TMP_FontAsset.CreateFontAsset(source, 48, 6, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            font.name = "GallerySans";
            AssetDatabase.CreateAsset(font, assetPath);
            AssetDatabase.AddObjectToAsset(font.material, font);
            foreach (var texture in font.atlasTextures) AssetDatabase.AddObjectToAsset(texture, font);
            EditorUtility.SetDirty(font);
        }
        // Keep the menu alphabet ready in Player builds. Dynamic expansion is
        // still available for file names that use other characters.
        var fontSettings = new SerializedObject(font);
        fontSettings.FindProperty("m_ClearDynamicDataOnBuild").boolValue = false;
        fontSettings.ApplyModifiedPropertiesWithoutUndo();
        var characters = new List<uint>();
        for (uint c = 32; c < 127; c++) characters.Add(c);
        for (uint c = 0x400; c < 0x460; c++) characters.Add(c);
        characters.AddRange(new uint[] { 0xD7, 0x2013, 0x2014, 0x2026, 0x2212 });
        font.TryAddCharacters(characters.ToArray(), out _);
        EditorUtility.SetDirty(font);
        foreach (var texture in font.atlasTextures) EditorUtility.SetDirty(texture);
        var settings = new SerializedObject(Resources.Load<TMP_Settings>("TMP Settings"));
        settings.FindProperty("m_defaultFontAsset").objectReferenceValue = font;
        settings.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();
        rounded = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/UI/GalleryRounded.png");
    }

    private static Sprite LoadMasterFrame()
    {
        const string path = "Assets/Art/Frames/Coherent/OrnateGoldMaster.png";
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        var textureSettings = new TextureImporterSettings();
        importer.ReadTextureSettings(textureSettings);
        textureSettings.spriteMeshType = SpriteMeshType.FullRect;
        importer.SetTextureSettings(textureSettings);
        importer.spritePixelsPerUnit = 100f;
        importer.spriteBorder = Vector4.one * 320f;
        importer.mipmapEnabled = false;
        importer.alphaIsTransparency = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    private static void PrepareDefaultPhoto()
    {
        var importer = AssetImporter.GetAtPath("Assets/Resources/ispu_1.png") as TextureImporter;
        if (importer == null) return;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.mipmapEnabled = false;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
    }

    private static Canvas CreateCanvas(string name, int order)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = order;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        return canvas;
    }

    private static T GetOrAdd<T>(GameObject go) where T : Component =>
        go.TryGetComponent<T>(out var component) ? component : go.AddComponent<T>();

    private static RectTransform CreateRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static Image CreateImage(string name, Transform parent, Color color, bool raycast = false)
    {
        var rect = CreateRect(name, parent);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color; image.raycastTarget = raycast;
        return image;
    }

    private static Image Rounded(string name, Transform parent, Color color, bool raycast = false)
    {
        var image = CreateImage(name, parent, color, raycast);
        image.sprite = rounded; image.type = Image.Type.Sliced;
        return image;
    }

    private static Image Circle(string name, Transform parent, Color color)
    {
        var image = CreateImage(name, parent, color);
        image.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
        return image;
    }

    private static void AddShadow(Image image)
    {
        var shadow = image.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.32f);
        shadow.effectDistance = new Vector2(0f, -8f);
    }

    private static RawImage CreateRawImage(string name, Transform parent, bool raycast)
    {
        var rect = CreateRect(name, parent);
        var image = rect.gameObject.AddComponent<RawImage>();
        image.raycastTarget = raycast;
        return image;
    }

    private static TextMeshProUGUI Text(string name, Transform parent, string value, float size,
        TextAlignmentOptions alignment = TextAlignmentOptions.Center)
    {
        var rect = CreateRect(name, parent);
        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font; text.text = value; text.fontSize = size;
        text.alignment = alignment; text.color = Ink; text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap; text.overflowMode = TextOverflowModes.Truncate;
        return text;
    }

    private static Button Button(string name, Transform parent, string label, Color color)
    {
        var image = Rounded(name, parent, color, true);
        var button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f);
        colors.selectedColor = Color.white;
        colors.pressedColor = new Color(0.8f, 0.8f, 0.8f);
        colors.disabledColor = new Color(1f, 1f, 1f, 0.35f);
        colors.fadeDuration = 0.12f; button.colors = colors;
        var text = Text("Label", button.transform, label, label == "×" || label == "+" || label == "−" ? 24f : 19f);
        Stretch(text.rectTransform, label == "×" ? 2f : 8f);
        return button;
    }

    private static Toggle Checkbox(string name, Transform parent, string label)
    {
        var hitArea = CreateImage(name, parent, Color.clear, true);
        var toggle = hitArea.gameObject.AddComponent<Toggle>();
        var track = Rounded("Track", hitArea.transform, Surface);
        track.rectTransform.anchorMin = track.rectTransform.anchorMax = new Vector2(1f, 0.5f);
        track.rectTransform.anchoredPosition = new Vector2(-28f, 0f);
        track.rectTransform.sizeDelta = new Vector2(56f, 30f);
        var thumb = Circle("Thumb", track.transform, Ink);
        Center(thumb.rectTransform, Vector2.one * 22f);
        toggle.targetGraphic = track;
        toggle.graphic = null;
        toggle.isOn = true;
        var colors = toggle.colors;
        colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f);
        colors.selectedColor = Color.white;
        colors.fadeDuration = 0.12f;
        toggle.colors = colors;
        hitArea.gameObject.AddComponent<PuzzleToggleStyle>().Configure(toggle, track, thumb);
        var text = Text("Label", hitArea.transform, label, 20f, TextAlignmentOptions.MidlineLeft);
        Stretch(text.rectTransform);
        text.rectTransform.offsetMax = new Vector2(-80f, 0f);
        return toggle;
    }

    private static TMP_Dropdown ChoiceDropdown(string name, Transform parent, IReadOnlyList<string> labels)
    {
        var resources = new TMP_DefaultControls.Resources
        {
            standard = rounded, background = rounded, inputField = rounded, mask = rounded,
            knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd"),
            checkmark = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Checkmark.psd"),
            dropdown = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/DropdownArrow.psd")
        };
        var root = TMP_DefaultControls.CreateDropdown(resources);
        root.name = name;
        root.transform.SetParent(parent, false);
        var dropdown = root.GetComponent<TMP_Dropdown>();
        root.GetComponent<Image>().color = Surface;
        dropdown.template.GetComponent<Image>().color = Card;
        AddShadow(dropdown.template.GetComponent<Image>());
        dropdown.template.sizeDelta = new Vector2(0f, labels.Count * 48f + 8f);
        dropdown.template.GetComponent<ScrollRect>().scrollSensitivity = 24f;
        var toggle = dropdown.template.GetComponentInChildren<Toggle>(true);
        ((RectTransform)toggle.transform).sizeDelta = new Vector2(0f, 48f);
        toggle.targetGraphic.color = Surface;
        toggle.graphic.color = Accent;
        var colors = toggle.colors;
        colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f);
        colors.selectedColor = colors.highlightedColor;
        colors.fadeDuration = 0.08f;
        toggle.colors = colors;
        foreach (var text in root.GetComponentsInChildren<TMP_Text>(true))
        {
            text.font = font; text.fontSize = 19f; text.color = Ink;
            text.alignment = TextAlignmentOptions.MidlineLeft; text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Truncate;
        }
        dropdown.ClearOptions();
        dropdown.AddOptions(new List<string>(labels));
        dropdown.captionText.rectTransform.offsetMin = new Vector2(16f, 6f);
        dropdown.captionText.rectTransform.offsetMax = new Vector2(-40f, -6f);
        var arrow = root.transform.Find("Arrow").GetComponent<Image>();
        arrow.enabled = false;
        arrow.rectTransform.anchoredPosition = new Vector2(-20f, 0f);
        arrow.rectTransform.sizeDelta = new Vector2(12f, 8f);
        for (var i = 0; i < 2; i++)
        {
            var arm = CreateImage("Chevron " + i, arrow.transform, Muted);
            Center(arm.rectTransform, new Vector2(2f, 8f));
            arm.rectTransform.anchoredPosition = new Vector2(i == 0 ? -2.5f : 2.5f, 0f);
            arm.rectTransform.localRotation = Quaternion.Euler(0f, 0f, i == 0 ? 45f : -45f);
        }
        var dropdownColors = dropdown.colors;
        dropdownColors.highlightedColor = new Color(1.15f, 1.15f, 1.15f);
        dropdownColors.selectedColor = Color.white;
        dropdownColors.fadeDuration = 0.12f;
        dropdown.colors = dropdownColors;
        dropdown.RefreshShownValue();
        return dropdown;
    }

    private static TMP_InputField Input(string name, Transform parent, bool numeric)
    {
        var image = Rounded(name, parent, new Color(0.07f, 0.08f, 0.10f), true);
        var input = image.gameObject.AddComponent<TMP_InputField>();
        var viewport = CreateRect("Text Area", image.transform);
        Stretch(viewport, 8f); viewport.gameObject.AddComponent<RectMask2D>();
        var text = Text("Text", viewport, "", numeric ? 22f : 20f, numeric ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft);
        Stretch(text.rectTransform);
        input.textViewport = viewport; input.textComponent = text; input.targetGraphic = image;
        input.contentType = numeric ? TMP_InputField.ContentType.IntegerNumber : TMP_InputField.ContentType.Standard;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.characterLimit = numeric ? 2 : 7;
        input.customCaretColor = true; input.caretColor = Color.white;
        input.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.35f);
        input.text = numeric ? "4" : "";
        return input;
    }

    private static void PadLabel(TMP_Text text, TextAlignmentOptions alignment, float padding)
    {
        text.alignment = alignment;
        text.margin = new Vector4(padding - 8f, 0f, padding - 8f, 0f);
    }

    private static void Stretch(RectTransform rect, float inset = 0f)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.one * inset; rect.offsetMax = -Vector2.one * inset;
    }

    private static void Center(RectTransform rect, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero; rect.sizeDelta = size;
    }

    private static void Top(RectTransform rect, float top, float height, float width, float x = 0f)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(x, -top); rect.sizeDelta = new Vector2(width, height);
    }

    private static void Bottom(RectTransform rect, float bottom, float height, float width, float x = 0f)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(x, bottom); rect.sizeDelta = new Vector2(width, height);
    }
}
#endif
