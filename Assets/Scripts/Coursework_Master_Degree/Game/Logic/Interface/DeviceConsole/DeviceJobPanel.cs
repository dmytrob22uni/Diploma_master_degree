using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Coursework_Master_Degree.Items.Computing;
using Coursework_Master_Degree.Items.Part;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.FFF.Jobs;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint.Types;

namespace Coursework_Master_Degree.Game.Logic.Interface.DeviceConsole
{
    /// <summary>
    /// M2 job picker, infill selector, estimates and validation, hosted inside
    /// the console's print-job card. Pure view: it reports Start print and lets
    /// DeviceController validate and queue the request.
    /// </summary>
    public sealed class DeviceJobPanel
    {
        private sealed class ObjectRow
        {
            public ObjectToPrintMetaSO Meta;
            public int Index;
            public Image Background;
            public Image SelectionBar;
            public TextMeshProUGUI NameText;
        }

        /// <summary>
        /// Console-facing estimate values. Built either from the current
        /// pre-print validation or from the queued/running/finished job's
        /// immutable request, so the same rows stay visible after Start print.
        /// </summary>
        private sealed class EstimateView
        {
            public float PrintSeconds;
            public float FilamentMeters;
            public float PreheatSeconds;
            public float CoolingSeconds;
            public float ParkSeconds;
            public float SupportsPrintSeconds;
            public float SupportsFilamentMeters;
            public float QualityMin;
            public float QualityMax;

            public float RealSeconds(float simulationMultiplier)
            {
                float multiplier = Mathf.Max(1.0f, simulationMultiplier);
                float simulated = PreheatSeconds + PrintSeconds +
                    CoolingSeconds;

                return simulated / multiplier + ParkSeconds;
            }
        }

        private const float ListWidth = 320.0f;
        private const float RowHeight = 44.0f;
        private const float RowSpacing = 6.0f;

        private readonly TMP_FontAsset font;
        private readonly Sprite boxSprite;
        private readonly ObjectToPrintMetasListSO catalog;
        private readonly List<ObjectRow> rows = new List<ObjectRow>();

        private readonly PrinterJobDraftStore drafts =
            new PrinterJobDraftStore();

        private Device device;
        private Printer lastPrinter;
        private PrinterJobDraftStore.PrinterDraft currentDraft;
        private PrintPlacement placement;
        private SpoolSlotId spoolSlotId = SpoolSlotId.None;
        private SimulationSpeedPreset simulationSpeed =
            SimulationSpeedSettings.DefaultPreset;
        private bool spoolInitialized;
        private int selectedIndex;
        private PrintSettings settings = PrintSettings.Default;

        private RawImage icon;
        private TextMeshProUGUI nameText;
        private TextMeshProUGUI heightText;
        private TextMeshProUGUI estimateText;
        private ScrollRect validationScroll;
        private RectTransform validationContent;
        private Button startButton;
        private TextMeshProUGUI startLabel;
        private Button placeButton;
        private TextMeshProUGUI placeLabel;
        private Button pauseButton;
        private TextMeshProUGUI pauseLabel;
        private Button hardStopButton;
        private TextMeshProUGUI hardStopLabel;
        private Button calibrateButton;
        private TextMeshProUGUI calibrateLabel;
        private bool hardStopArmed;
        private float hardStopArmedUntil;

        private readonly List<Button> infillButtons = new List<Button>();
        private readonly List<TextMeshProUGUI> infillLabels =
            new List<TextMeshProUGUI>();
        private readonly List<Button> layerButtons = new List<Button>();
        private readonly List<TextMeshProUGUI> layerLabels =
            new List<TextMeshProUGUI>();
        private readonly List<Button> speedButtons = new List<Button>();
        private readonly List<TextMeshProUGUI> speedLabels =
            new List<TextMeshProUGUI>();
        private readonly List<Button> supportsButtons = new List<Button>();
        private readonly List<TextMeshProUGUI> supportsLabels =
            new List<TextMeshProUGUI>();
        private readonly List<Button> spoolButtons = new List<Button>();
        private readonly List<TextMeshProUGUI> spoolLabels =
            new List<TextMeshProUGUI>();
        private TextMeshProUGUI spoolRowLabel;
        private readonly List<Button> simulationSpeedButtons =
            new List<Button>();
        private readonly List<TextMeshProUGUI> simulationSpeedLabels =
            new List<TextMeshProUGUI>();
        private string lastValidationSignature = string.Empty;
        private string lastValidationUiSignature = string.Empty;

        public DeviceJobPanel(
            TMP_FontAsset fontAsset,
            Sprite sprite,
            ObjectToPrintMetasListSO objectCatalog)
        {
            font = fontAsset;
            boxSprite = sprite;
            catalog = objectCatalog;
        }

        public event System.Action<
            Printer,
            ObjectToPrintMetaSO,
            PrintSettings,
            SpoolSlotId,
            PrintPlacement> StartRequested;

        public event System.Action<
            Printer,
            ObjectToPrintMetaSO,
            PrintSettings,
            PrintPlacement> PlaceOnBedRequested;

        public void Build(RectTransform card)
        {
            TextMeshProUGUI heading = DeviceConsoleStyle.CreateText(
                "job_heading",
                card,
                "PRINT JOB",
                DeviceConsoleStyle.FontHeading,
                TextAlignmentOptions.TopLeft,
                DeviceConsoleStyle.Text,
                font,
                true);

            DeviceConsoleStyle.SetRect(
                (RectTransform)heading.transform,
                new Vector2(0.0f, 1.0f),
                new Vector2(0.0f, 1.0f),
                new Vector2(DeviceConsoleStyle.Margin, -10.0f),
                new Vector2(300.0f, 24.0f));

            BuildObjectList(card);
            BuildDetails(card);
            RefreshRows();
        }

        public void SetDevice(Device target)
        {
            if (device != target)
            {
                drafts.Clear();
                currentDraft = null;
                placement = null;
                lastPrinter = null;
                selectedIndex = 0;
                spoolInitialized = false;
                hardStopArmed = false;
            }

            device = target;
        }

        public void SetPlacement(PrintPlacement value)
        {
            placement = value;
            StoreCurrentDraft();
            Refresh();
        }

        public void Refresh()
        {
            RefreshRows();

            ObjectToPrintMetaSO meta = CurrentMeta;
            Printer printer = device != null ? device.ActivePrinter : null;

            if (printer != lastPrinter)
            {
                StoreCurrentDraft();
                lastPrinter = printer;
                currentDraft = drafts.For(printer);
                LoadCurrentDraft();
                hardStopArmed = false;
                simulationSpeed = printer != null
                    ? SimulationSpeedSettings.Closest(
                        printer.SimulationSpeedMultiplier)
                    : SimulationSpeedSettings.DefaultPreset;
            }
            else if (currentDraft == null)
            {
                currentDraft = drafts.For(printer);
                LoadCurrentDraft();
            }

            if (!spoolInitialized ||
                !spoolSlotId.IsValid ||
                printer == null ||
                printer.GetSpoolSlot(spoolSlotId) == null)
            {
                spoolSlotId = ChooseDefaultSpoolSlotId(printer);
                spoolInitialized = true;
                currentDraft.SpoolSlotId = spoolSlotId.Value;
                currentDraft.SpoolInitialized = true;
            }

            if (hardStopArmed &&
                Time.unscaledTime >= hardStopArmedUntil)
            {
                hardStopArmed = false;
            }

            if (icon != null)
            {
                icon.texture = meta != null ? meta.Icon : null;
                icon.enabled = icon.texture != null;
            }

            if (nameText != null)
            {
                nameText.text = meta != null
                    ? meta.Name
                    : "No object selected";
            }

            ObjectToPrintGeometry geometry =
                ObjectToPrintSizing.GetGeometry(meta);

            if (heightText != null)
            {
                Vector3 size = geometry.Size;
                heightText.text = size.y > 0.0f
                    ? $"{size.y * 100.0f:0.#} cm tall"
                    : "Size unavailable";
            }

            PrintJobValidationResult result = PrintJobValidator.Validate(
                device,
                printer,
                meta,
                settings,
                spoolSlotId,
                placement);

            PrinterJob statusJob = FindStatusJob(printer);
            PrintJobRequest jobRequest = FindJobRequest(printer, statusJob);
            EstimateView estimate = jobRequest != null
                ? CreateJobEstimateView(jobRequest, printer, statusJob)
                : CreatePreviewEstimateView(result);

            if (estimateText != null)
            {
                float simulationMultiplier = printer != null
                    ? printer.SimulationSpeedMultiplier
                    : SimulationSpeedSettings.Multiplier(simulationSpeed);
                string timeText = estimate != null
                    ? FormatEstimateTime(
                        estimate.PrintSeconds,
                        estimate.RealSeconds(simulationMultiplier),
                        simulationMultiplier)
                    : "—";
                string filamentText = estimate != null
                    ? $"{estimate.FilamentMeters:0.0} m"
                    : "—";
                float qualityMin = estimate != null
                    ? estimate.QualityMin
                    : result.EstimatedQualityMin;
                float qualityMax = estimate != null
                    ? estimate.QualityMax
                    : result.EstimatedQualityMax;

                estimateText.text =
                    $"{timeText}  |  {filamentText}  |  " +
                    $"raw {qualityMin:0}-{qualityMax:0}";
            }

            LogValidationIfChanged(result);
            RefreshValidationUi(result, printer);

            bool canStart = printer != null &&
                printer.OperationalState == PrinterOperationalState.Idle &&
                !printer.IsBusy &&
                placement != null &&
                result.IsValid;

            if (startButton != null)
            {
                startButton.interactable = canStart;
            }

            if (startLabel != null)
            {
                startLabel.color = canStart
                    ? DeviceConsoleStyle.Text
                    : DeviceConsoleStyle.TextDisabled;
            }

            bool canPlace = printer != null &&
                meta != null &&
                printer.OperationalState == PrinterOperationalState.Idle &&
                !printer.IsBusy &&
                printer.Motion != null &&
                printer.ResolvedBedAnchor != null;

            if (placeButton != null)
            {
                placeButton.interactable = canPlace;
            }

            if (placeLabel != null)
            {
                placeLabel.color = canPlace
                    ? DeviceConsoleStyle.Text
                    : DeviceConsoleStyle.TextDisabled;
            }

            bool canPause = printer != null &&
                (printer.OperationalState == PrinterOperationalState.Printing ||
                 printer.OperationalState == PrinterOperationalState.Paused);

            SetControl(
                pauseButton,
                pauseLabel,
                canPause,
                printer != null &&
                printer.OperationalState == PrinterOperationalState.Paused
                    ? "Resume"
                    : "Pause");

            bool canHardStop = printer != null &&
                (printer.OperationalState == PrinterOperationalState.Preheating ||
                 printer.OperationalState == PrinterOperationalState.Printing ||
                 printer.OperationalState == PrinterOperationalState.Paused ||
                 printer.OperationalState == PrinterOperationalState.Calibrating);

            SetControl(
                hardStopButton,
                hardStopLabel,
                canHardStop,
                hardStopArmed ? "Confirm stop" : "Hard stop");

            bool canCalibrate = printer != null &&
                printer.OperationalState == PrinterOperationalState.Idle &&
                !printer.IsBusy &&
                printer.Motion != null &&
                printer.ResolvedBedAnchor != null;

            SetControl(
                calibrateButton,
                calibrateLabel,
                canCalibrate,
                "Calibrate");

            RefreshPresetStyles(
                layerButtons,
                layerLabels,
                (int)settings.Layer);
            RefreshPresetStyles(
                speedButtons,
                speedLabels,
                (int)settings.Speed);
            RefreshPresetStyles(
                supportsButtons,
                supportsLabels,
                (int)settings.Supports);
            int selectedSpoolIndex = printer != null
                ? printer.GetSpoolSlotIndex(spoolSlotId)
                : -1;

            RefreshSpoolRow(printer);
            RefreshPresetStyles(
                spoolButtons,
                spoolLabels,
                selectedSpoolIndex);
            RefreshPresetStyles(
                simulationSpeedButtons,
                simulationSpeedLabels,
                (int)simulationSpeed);
            RefreshPresetStyles(
                infillButtons,
                infillLabels,
                (int)settings.Infill);

            StoreCurrentDraft();
        }

        private void LoadCurrentDraft()
        {
            if (currentDraft == null)
            {
                return;
            }

            int count = catalog != null &&
                catalog.ObjectToPrintMetasList != null
                    ? catalog.ObjectToPrintMetasList.Length
                    : 0;

            selectedIndex = count > 0
                ? Mathf.Clamp(currentDraft.SelectedIndex, 0, count - 1)
                : 0;
            currentDraft.SelectedIndex = selectedIndex;

            spoolSlotId = new SpoolSlotId(currentDraft.SpoolSlotId);
            spoolInitialized = currentDraft.SpoolInitialized;

            ObjectToPrintMetaSO meta = CurrentMeta;

            if (meta == null)
            {
                settings = PrintSettings.Default;
                placement = null;
                return;
            }

            PrinterJobDraftStore.ObjectDraft draft =
                currentDraft.GetObject(meta);

            settings = draft.Settings;
            placement = draft.Placement;
        }

        private void StoreCurrentDraft()
        {
            if (currentDraft == null)
            {
                return;
            }

            currentDraft.SelectedIndex = selectedIndex;
            currentDraft.SpoolSlotId = spoolSlotId.Value;
            currentDraft.SpoolInitialized = spoolInitialized;

            ObjectToPrintMetaSO meta = CurrentMeta;

            if (meta == null)
            {
                return;
            }

            PrinterJobDraftStore.ObjectDraft draft =
                currentDraft.GetObject(meta);

            draft.Settings = settings;
            draft.Placement = placement;
        }

        private ObjectToPrintMetaSO CurrentMeta
        {
            get
            {
                if (catalog == null ||
                    catalog.ObjectToPrintMetasList == null ||
                    catalog.ObjectToPrintMetasList.Length == 0)
                {
                    return null;
                }

                selectedIndex = Mathf.Clamp(
                    selectedIndex,
                    0,
                    catalog.ObjectToPrintMetasList.Length - 1);

                return catalog.ObjectToPrintMetasList[selectedIndex];
            }
        }

        private void BuildObjectList(RectTransform card)
        {
            RectTransform listCard =
                DeviceConsoleStyle.CreateRect("objects_card", card);

            listCard.anchorMin = new Vector2(0.0f, 0.0f);
            listCard.anchorMax = new Vector2(0.0f, 1.0f);
            listCard.pivot = new Vector2(0.0f, 0.5f);
            listCard.offsetMin = new Vector2(DeviceConsoleStyle.Margin, 20.0f);
            listCard.offsetMax = new Vector2(
                DeviceConsoleStyle.Margin + ListWidth,
                -40.0f);

            Image cardImage = listCard.gameObject.AddComponent<Image>();
            cardImage.color = DeviceConsoleStyle.BoxGray;
            cardImage.raycastTarget = false;

            TextMeshProUGUI title = DeviceConsoleStyle.CreateText(
                "objects_title",
                listCard,
                "OBJECTS",
                DeviceConsoleStyle.FontSmall,
                TextAlignmentOptions.TopLeft,
                DeviceConsoleStyle.Text,
                font,
                true);

            DeviceConsoleStyle.SetRect(
                (RectTransform)title.transform,
                new Vector2(0.0f, 1.0f),
                new Vector2(0.0f, 1.0f),
                new Vector2(12.0f, -10.0f),
                new Vector2(200.0f, 22.0f));

            RectTransform scroll =
                DeviceConsoleStyle.CreateRect("objects_scroll", listCard);

            scroll.anchorMin = Vector2.zero;
            scroll.anchorMax = Vector2.one;
            scroll.offsetMin = new Vector2(10.0f, 10.0f);
            scroll.offsetMax = new Vector2(-10.0f, -38.0f);

            ScrollRect scrollRect = scroll.gameObject.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 40.0f;

            RectTransform viewport =
                DeviceConsoleStyle.CreateRect("viewport", scroll);

            DeviceConsoleStyle.Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();

            Image viewportHit = viewport.gameObject.AddComponent<Image>();
            viewportHit.color = new Color(0.0f, 0.0f, 0.0f, 0.0f);
            viewportHit.raycastTarget = true;

            RectTransform content =
                DeviceConsoleStyle.CreateRect("content", viewport);

            content.anchorMin = new Vector2(0.0f, 1.0f);
            content.anchorMax = new Vector2(1.0f, 1.0f);
            content.pivot = new Vector2(0.5f, 1.0f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;

            VerticalLayoutGroup layout =
                content.gameObject.AddComponent<VerticalLayoutGroup>();

            layout.spacing = RowSpacing;
            layout.padding = new RectOffset(0, 0, 0, 0);
            layout.childControlWidth = true;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            ContentSizeFitter fitter =
                content.gameObject.AddComponent<ContentSizeFitter>();

            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scrollRect.viewport = viewport;
            scrollRect.content = content;

            BuildObjectRows(content);
        }

        private void BuildObjectRows(RectTransform content)
        {
            ObjectToPrintMetaSO[] metas = catalog != null
                ? catalog.ObjectToPrintMetasList
                : null;

            if (metas == null || metas.Length == 0)
            {
                TextMeshProUGUI emptyText = DeviceConsoleStyle.CreateText(
                    "objects_empty",
                    content,
                    "No objects in the catalog.",
                    DeviceConsoleStyle.FontSmall,
                    TextAlignmentOptions.TopLeft,
                    DeviceConsoleStyle.TextMuted,
                    font);

                RectTransform emptyRect =
                    (RectTransform)emptyText.transform;

                emptyRect.sizeDelta = new Vector2(0.0f, 60.0f);

                LayoutElement emptyLayout =
                    emptyText.gameObject.AddComponent<LayoutElement>();

                emptyLayout.preferredHeight = 60.0f;
                emptyLayout.flexibleWidth = 1.0f;
                return;
            }

            List<ObjectToPrintType?> order = new List<ObjectToPrintType?>();
            Dictionary<ObjectToPrintType?, List<int>> groups =
                new Dictionary<ObjectToPrintType?, List<int>>();

            for (int i = 0; i < metas.Length; i++)
            {
                if (metas[i] == null)
                {
                    continue;
                }

                ObjectToPrintType? type = GetPrimaryType(metas[i]);

                if (!groups.TryGetValue(type, out List<int> indices))
                {
                    indices = new List<int>();
                    groups.Add(type, indices);
                    order.Add(type);
                }

                indices.Add(i);
            }

            for (int i = 0; i < order.Count; i++)
            {
                ObjectToPrintType? type = order[i];

                if (type.HasValue)
                {
                    CreateSectionHeader(
                        content,
                        type.Value.ToString().ToUpperInvariant());
                }
                else
                {
                    CreateSectionHeader(content, "OTHER");
                }

                List<int> indices = groups[type];

                for (int j = 0; j < indices.Count; j++)
                {
                    int index = indices[j];
                    CreateObjectRow(content, metas[index], index);
                }
            }
        }

        private void CreateSectionHeader(RectTransform content, string title)
        {
            TextMeshProUGUI header = DeviceConsoleStyle.CreateText(
                "object_section",
                content,
                title,
                DeviceConsoleStyle.FontSmall,
                TextAlignmentOptions.MidlineLeft,
                DeviceConsoleStyle.TextMuted,
                font,
                true);

            RectTransform headerRect = (RectTransform)header.transform;
            headerRect.sizeDelta = new Vector2(0.0f, 24.0f);

            LayoutElement layout =
                header.gameObject.AddComponent<LayoutElement>();

            layout.preferredHeight = 24.0f;
            layout.flexibleWidth = 1.0f;
        }

        private static ObjectToPrintType? GetPrimaryType(
            ObjectToPrintMetaSO meta)
        {
            if (meta.ObjectToPrintTypes == null ||
                meta.ObjectToPrintTypes.Length == 0)
            {
                return null;
            }

            return meta.ObjectToPrintTypes[0];
        }

        private void CreateObjectRow(
            RectTransform content,
            ObjectToPrintMetaSO meta,
            int index)
        {
            RectTransform row = DeviceConsoleStyle.CreateRect(
                "object_row",
                content);

            row.sizeDelta = new Vector2(0.0f, RowHeight);

            LayoutElement layout =
                row.gameObject.AddComponent<LayoutElement>();

            layout.preferredHeight = RowHeight;
            layout.flexibleWidth = 1.0f;

            Image background = row.gameObject.AddComponent<Image>();
            background.color = DeviceConsoleStyle.Panel;
            background.raycastTarget = true;

            if (boxSprite != null)
            {
                background.sprite = boxSprite;
                background.type = Image.Type.Sliced;
            }

            Button button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            button.navigation = new Navigation { mode = Navigation.Mode.None };

            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.84f, 0.84f, 0.84f, 1.0f);
            colors.pressedColor = new Color(0.68f, 0.68f, 0.68f, 1.0f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.72f, 0.72f, 0.72f, 0.5f);
            button.colors = colors;

            Image selectionBar = DeviceConsoleStyle.CreateImage(
                "selection_bar",
                row,
                DeviceConsoleStyle.Text);

            RectTransform barRect = (RectTransform)selectionBar.transform;
            barRect.anchorMin = new Vector2(0.0f, 0.0f);
            barRect.anchorMax = new Vector2(0.0f, 1.0f);
            barRect.pivot = new Vector2(0.0f, 0.5f);
            barRect.anchoredPosition = Vector2.zero;
            barRect.sizeDelta = new Vector2(4.0f, 0.0f);

            TextMeshProUGUI name = DeviceConsoleStyle.CreateText(
                "name",
                row,
                meta.Name,
                DeviceConsoleStyle.FontBody,
                TextAlignmentOptions.MidlineLeft,
                DeviceConsoleStyle.Text,
                font);

            RectTransform nameRect = (RectTransform)name.transform;
            nameRect.anchorMin = Vector2.zero;
            nameRect.anchorMax = Vector2.one;
            nameRect.offsetMin = new Vector2(14.0f, 8.0f);
            nameRect.offsetMax = new Vector2(-12.0f, -8.0f);

            int capturedIndex = index;

            button.onClick.AddListener(() =>
            {
                StoreCurrentDraft();
                selectedIndex = capturedIndex;

                if (currentDraft != null)
                {
                    currentDraft.SelectedIndex = selectedIndex;
                }

                LoadCurrentDraft();
                Refresh();
            });

            rows.Add(new ObjectRow
            {
                Meta = meta,
                Index = index,
                Background = background,
                SelectionBar = selectionBar,
                NameText = name
            });
        }

        private void BuildDetails(RectTransform card)
        {
            RectTransform details =
                DeviceConsoleStyle.CreateRect("job_details", card);

            details.anchorMin = Vector2.zero;
            details.anchorMax = Vector2.one;
            details.offsetMin = new Vector2(
                DeviceConsoleStyle.Margin + ListWidth + 20.0f,
                20.0f);
            details.offsetMax = new Vector2(
                -DeviceConsoleStyle.Margin,
                -40.0f);

            RectTransform iconRect =
                DeviceConsoleStyle.CreateRect("object_icon", details);

            icon = iconRect.gameObject.AddComponent<RawImage>();
            icon.color = Color.white;
            icon.raycastTarget = false;

            DeviceConsoleStyle.SetRect(
                iconRect,
                new Vector2(0.0f, 1.0f),
                new Vector2(0.0f, 1.0f),
                Vector2.zero,
                new Vector2(56.0f, 56.0f));

            nameText = DeviceConsoleStyle.CreateText(
                "object_name",
                details,
                "No object selected",
                DeviceConsoleStyle.FontTitle,
                TextAlignmentOptions.TopLeft,
                DeviceConsoleStyle.Text,
                font,
                true);

            DeviceConsoleStyle.SetRect(
                (RectTransform)nameText.transform,
                new Vector2(0.0f, 1.0f),
                new Vector2(0.0f, 1.0f),
                new Vector2(66.0f, -2.0f),
                new Vector2(700.0f, 28.0f));

            heightText = DeviceConsoleStyle.CreateText(
                "object_height",
                details,
                string.Empty,
                DeviceConsoleStyle.FontSmall,
                TextAlignmentOptions.TopLeft,
                DeviceConsoleStyle.TextMuted,
                font);

            DeviceConsoleStyle.SetRect(
                (RectTransform)heightText.transform,
                new Vector2(0.0f, 1.0f),
                new Vector2(0.0f, 1.0f),
                new Vector2(66.0f, -32.0f),
                new Vector2(700.0f, 22.0f));

            BuildPresetRow(
                details,
                "LAYER",
                -58.0f,
                new[]
                {
                    LayerHeightSettings.Label(LayerHeightPreset.Draft),
                    LayerHeightSettings.Label(LayerHeightPreset.Normal),
                    LayerHeightSettings.Label(LayerHeightPreset.Fine)
                },
                index => settings.Layer = (LayerHeightPreset)index,
                layerButtons,
                layerLabels);

            BuildPresetRow(
                details,
                "SPEED",
                -90.0f,
                new[]
                {
                    PrintSpeedSettings.Label(PrintSpeedPreset.Slow),
                    PrintSpeedSettings.Label(PrintSpeedPreset.Normal),
                    PrintSpeedSettings.Label(PrintSpeedPreset.Fast)
                },
                index => settings.Speed = (PrintSpeedPreset)index,
                speedButtons,
                speedLabels);

            BuildPresetRow(
                details,
                "INFILL",
                -122.0f,
                new[]
                {
                    InfillSettings.Label(InfillPattern.None),
                    InfillSettings.Label(InfillPattern.Grid),
                    InfillSettings.Label(InfillPattern.Gyroid)
                },
                index => settings.Infill = (InfillPattern)index,
                infillButtons,
                infillLabels);

            BuildPresetRow(
                details,
                "SUPPORTS",
                -154.0f,
                new[]
                {
                    SupportsSettings.Label(SupportsMode.None),
                    SupportsSettings.Label(SupportsMode.Auto)
                },
                index => settings.Supports = (SupportsMode)index,
                supportsButtons,
                supportsLabels);

            spoolRowLabel = BuildPresetRow(
                details,
                "SPOOL",
                -186.0f,
                new[] { "Spool 1", "Spool 2", "Spool 3", "Spool 4" },
                SelectSpoolSlot,
                spoolButtons,
                spoolLabels);

            BuildPresetRow(
                details,
                "SIM SPEED",
                -218.0f,
                new[]
                {
                    SimulationSpeedSettings.Label(
                        SimulationSpeedPreset.RealTime),
                    SimulationSpeedSettings.Label(
                        SimulationSpeedPreset.Fast),
                    SimulationSpeedSettings.Label(
                        SimulationSpeedPreset.Quick),
                    SimulationSpeedSettings.Label(
                        SimulationSpeedPreset.Turbo),
                    SimulationSpeedSettings.Label(
                        SimulationSpeedPreset.Hyper)
                },
                SelectSimulationSpeed,
                simulationSpeedButtons,
                simulationSpeedLabels);

            estimateText = DeviceConsoleStyle.CreateText(
                "estimates",
                details,
                string.Empty,
                DeviceConsoleStyle.FontSmall,
                TextAlignmentOptions.TopLeft,
                DeviceConsoleStyle.Text,
                font);

            DeviceConsoleStyle.SetRect(
                (RectTransform)estimateText.transform,
                new Vector2(0.0f, 1.0f),
                new Vector2(0.0f, 1.0f),
                new Vector2(0.0f, -252.0f),
                new Vector2(700.0f, 24.0f));

            BuildValidationViewport(details);

            placeButton = DeviceConsoleStyle.CreateButton(
                "place_button",
                details,
                "Place on bed",
                font,
                boxSprite,
                out placeLabel);

            DeviceConsoleStyle.SetRect(
                (RectTransform)placeButton.transform,
                new Vector2(1.0f, 0.0f),
                new Vector2(1.0f, 0.0f),
                new Vector2(-210.0f, 0.0f),
                new Vector2(180.0f, 44.0f));

            placeButton.onClick.AddListener(HandlePlaceOnBedClicked);

            pauseButton = DeviceConsoleStyle.CreateButton(
                "pause_button",
                details,
                "Pause",
                font,
                boxSprite,
                out pauseLabel);

            DeviceConsoleStyle.SetRect(
                (RectTransform)pauseButton.transform,
                new Vector2(0.0f, 0.0f),
                new Vector2(0.0f, 0.0f),
                new Vector2(0.0f, 50.0f),
                new Vector2(118.0f, 38.0f));

            pauseButton.onClick.AddListener(HandlePauseClicked);

            hardStopButton = DeviceConsoleStyle.CreateButton(
                "hard_stop_button",
                details,
                "Hard stop",
                font,
                boxSprite,
                out hardStopLabel);

            DeviceConsoleStyle.SetRect(
                (RectTransform)hardStopButton.transform,
                new Vector2(0.0f, 0.0f),
                new Vector2(0.0f, 0.0f),
                new Vector2(126.0f, 50.0f),
                new Vector2(132.0f, 38.0f));

            hardStopButton.onClick.AddListener(HandleHardStopClicked);

            calibrateButton = DeviceConsoleStyle.CreateButton(
                "calibrate_button",
                details,
                "Calibrate",
                font,
                boxSprite,
                out calibrateLabel);

            DeviceConsoleStyle.SetRect(
                (RectTransform)calibrateButton.transform,
                new Vector2(0.0f, 0.0f),
                new Vector2(0.0f, 0.0f),
                new Vector2(266.0f, 50.0f),
                new Vector2(122.0f, 38.0f));

            calibrateButton.onClick.AddListener(HandleCalibrateClicked);

            startButton = DeviceConsoleStyle.CreateButton(
                "start_button",
                details,
                "Start print",
                font,
                boxSprite,
                out startLabel);

            DeviceConsoleStyle.SetRect(
                (RectTransform)startButton.transform,
                new Vector2(1.0f, 0.0f),
                new Vector2(1.0f, 0.0f),
                Vector2.zero,
                new Vector2(200.0f, 44.0f));

            startButton.onClick.AddListener(HandleStartClicked);
        }

        private TextMeshProUGUI BuildPresetRow(
            RectTransform details,
            string title,
            float y,
            string[] labels,
            System.Action<int> onSelected,
            List<Button> buttons,
            List<TextMeshProUGUI> texts)
        {
            TextMeshProUGUI label = DeviceConsoleStyle.CreateText(
                $"{title}_label",
                details,
                title,
                DeviceConsoleStyle.FontSmall,
                TextAlignmentOptions.MidlineLeft,
                DeviceConsoleStyle.Text,
                font,
                true);

            label.textWrappingMode = TextWrappingModes.NoWrap;

            DeviceConsoleStyle.SetRect(
                (RectTransform)label.transform,
                new Vector2(0.0f, 1.0f),
                new Vector2(0.0f, 1.0f),
                new Vector2(0.0f, y),
                new Vector2(120.0f, 30.0f));

            for (int i = 0; i < labels.Length; i++)
            {
                int captured = i;

                Button button = DeviceConsoleStyle.CreateButton(
                    $"{title}_{i}",
                    details,
                    labels[i],
                    font,
                    boxSprite,
                    out TextMeshProUGUI buttonLabel);

                DeviceConsoleStyle.SetRect(
                    (RectTransform)button.transform,
                    new Vector2(0.0f, 1.0f),
                    new Vector2(0.0f, 1.0f),
                    new Vector2(128.0f + i * 98.0f, y),
                    new Vector2(92.0f, 30.0f));

                button.onClick.AddListener(() =>
                {
                    onSelected(captured);
                    Refresh();
                });

                buttons.Add(button);
                texts.Add(buttonLabel);
            }

            return label;
        }

        private void SelectSpoolSlot(int index)
        {
            Printer printer = device != null ? device.ActivePrinter : null;

            if (printer == null ||
                index < 0 ||
                index >= printer.SpoolSlotCount)
            {
                return;
            }

            SpoolSlotDefinition slot = printer.SpoolSlotDefinitions[index];

            if (slot == null || string.IsNullOrEmpty(slot.Id))
            {
                return;
            }

            spoolSlotId = new SpoolSlotId(slot.Id);
            spoolInitialized = true;

            if (currentDraft != null)
            {
                currentDraft.SpoolSlotId = spoolSlotId.Value;
                currentDraft.SpoolInitialized = true;
            }
        }

        private void SelectSimulationSpeed(int index)
        {
            simulationSpeed = (SimulationSpeedPreset)index;

            Printer printer = device != null ? device.ActivePrinter : null;

            if (printer != null)
            {
                printer.SimulationSpeedMultiplier =
                    SimulationSpeedSettings.Multiplier(simulationSpeed);
            }

            Refresh();
        }

        private void HandlePauseClicked()
        {
            Printer printer = device != null ? device.ActivePrinter : null;

            if (printer == null)
            {
                return;
            }

            if (printer.OperationalState == PrinterOperationalState.Paused)
            {
                if (!printer.TryResume(out string reason))
                {
                    Debug.LogWarning($"[DeviceJobPanel] {reason}", printer);
                }
            }
            else if (!printer.TryPause(out string reason))
            {
                Debug.LogWarning($"[DeviceJobPanel] {reason}", printer);
            }

            Refresh();
        }

        private void HandleHardStopClicked()
        {
            Printer printer = device != null ? device.ActivePrinter : null;

            if (printer == null)
            {
                return;
            }

            if (!hardStopArmed ||
                Time.unscaledTime >= hardStopArmedUntil)
            {
                hardStopArmed = true;
                hardStopArmedUntil = Time.unscaledTime + 3.0f;
                Refresh();
                return;
            }

            hardStopArmed = false;
            printer.HardStop();
            Refresh();
        }

        private void HandleCalibrateClicked()
        {
            Printer printer = device != null ? device.ActivePrinter : null;

            if (printer == null)
            {
                return;
            }

            if (!printer.TryStartCalibration(out string reason))
            {
                Debug.LogWarning($"[DeviceJobPanel] {reason}", printer);
            }

            Refresh();
        }

        private void HandleStartClicked()
        {
            Printer printer = device != null ? device.ActivePrinter : null;
            ObjectToPrintMetaSO meta = CurrentMeta;

            if (printer == null || meta == null)
            {
                return;
            }

            StartRequested?.Invoke(
                printer,
                meta,
                settings,
                spoolSlotId,
                placement);
        }

        private void HandlePlaceOnBedClicked()
        {
            Printer printer = device != null ? device.ActivePrinter : null;
            ObjectToPrintMetaSO meta = CurrentMeta;

            if (printer == null || meta == null)
            {
                return;
            }

            PlaceOnBedRequested?.Invoke(
                printer,
                meta,
                settings,
                placement);
        }

        private void RefreshRows()
        {
            if (rows.Count == 0)
            {
                return;
            }

            int active = CurrentMeta != null ? selectedIndex : -1;

            for (int i = 0; i < rows.Count; i++)
            {
                ObjectRow row = rows[i];
                bool isActive = row.Index == active;

                row.Background.color = isActive
                    ? DeviceConsoleStyle.RowActive
                    : DeviceConsoleStyle.RowIdle;

                row.SelectionBar.gameObject.SetActive(isActive);
                row.NameText.fontStyle = isActive
                    ? FontStyles.Bold
                    : FontStyles.Normal;
            }
        }

        private void LogValidationIfChanged(PrintJobValidationResult result)
        {
            System.Text.StringBuilder signature = new System.Text.StringBuilder();

            for (int i = 0; i < result.Errors.Count; i++)
            {
                signature.Append("E:").Append(result.Errors[i]).Append('|');
            }

            for (int i = 0; i < result.Warnings.Count; i++)
            {
                signature.Append("W:").Append(result.Warnings[i]).Append('|');
            }

            string current = signature.ToString();

            if (current == lastValidationSignature)
            {
                return;
            }

            lastValidationSignature = current;

            if (result.Errors.Count == 0 && result.Warnings.Count == 0)
            {
                return;
            }

            System.Text.StringBuilder report = new System.Text.StringBuilder();
            report.AppendLine("[PrintJobValidator]");

            for (int i = 0; i < result.Errors.Count; i++)
            {
                report.Append("- BLOCK: ").AppendLine(result.Errors[i]);
            }

            for (int i = 0; i < result.Warnings.Count; i++)
            {
                report.Append("- WARN: ").AppendLine(result.Warnings[i]);
            }

            if (result.Errors.Count > 0)
            {
                Debug.LogError(report.ToString());
            }
            else
            {
                Debug.LogWarning(report.ToString());
            }
        }

        private static void SetControl(
            Button button,
            TextMeshProUGUI label,
            bool enabled,
            string text)
        {
            if (button != null)
            {
                button.interactable = enabled;
            }

            if (label != null)
            {
                label.text = text;
                label.color = enabled
                    ? DeviceConsoleStyle.Text
                    : DeviceConsoleStyle.TextDisabled;
            }
        }

        private static SpoolSlotId ChooseDefaultSpoolSlotId(Printer printer)
        {
            if (printer == null || printer.SpoolSlotCount == 0)
            {
                return SpoolSlotId.None;
            }

            SpoolSlotDefinition first = null;

            for (int i = 0; i < printer.SpoolSlotCount; i++)
            {
                SpoolSlotDefinition slot = printer.SpoolSlotDefinitions[i];

                if (slot == null || string.IsNullOrEmpty(slot.Id))
                {
                    continue;
                }

                if (first == null)
                {
                    first = slot;
                }

                if (printer.GetSpoolLocation(slot)?.IsOccupied == true)
                {
                    return new SpoolSlotId(slot.Id);
                }
            }

            return first != null
                ? new SpoolSlotId(first.Id)
                : SpoolSlotId.None;
        }

        private void RefreshSpoolRow(Printer printer)
        {
            int count = printer != null
                ? Mathf.Min(printer.SpoolSlotCount, spoolButtons.Count)
                : 0;
            bool show = count > 1;

            if (spoolRowLabel != null)
            {
                spoolRowLabel.gameObject.SetActive(show);
            }

            for (int i = 0; i < spoolButtons.Count; i++)
            {
                bool visible = show && i < count;

                if (spoolButtons[i] != null)
                {
                    spoolButtons[i].gameObject.SetActive(visible);
                }

                if (!visible || spoolLabels[i] == null)
                {
                    continue;
                }

                SpoolSlotDefinition slot = printer.SpoolSlotDefinitions[i];
                string label = slot != null
                    ? slot.DisplayLabel
                    : $"Spool {i + 1}";

                spoolLabels[i].text = string.IsNullOrWhiteSpace(label)
                    ? $"Spool {i + 1}"
                    : label;
            }
        }

        private static void RefreshPresetStyles(
            List<Button> buttons,
            List<TextMeshProUGUI> labels,
            int selectedIndex)
        {
            for (int i = 0; i < buttons.Count; i++)
            {
                bool selected = i == selectedIndex;

                if (labels[i] != null)
                {
                    labels[i].fontStyle = selected
                        ? FontStyles.Bold
                        : FontStyles.Normal;
                }

                if (buttons[i].targetGraphic is Image image)
                {
                    image.color = selected
                        ? DeviceConsoleStyle.BoxWhite
                        : new Color(1.0f, 1.0f, 1.0f, 0.45f);
                }
            }
        }

        private void BuildValidationViewport(RectTransform details)
        {
            RectTransform scrollRectTransform =
                DeviceConsoleStyle.CreateRect("validation_scroll", details);

            scrollRectTransform.anchorMin = Vector2.zero;
            scrollRectTransform.anchorMax = Vector2.one;
            scrollRectTransform.offsetMin = new Vector2(0.0f, 96.0f);
            scrollRectTransform.offsetMax = new Vector2(0.0f, -276.0f);

            Image background =
                scrollRectTransform.gameObject.AddComponent<Image>();

            background.color = new Color(0.0f, 0.0f, 0.0f, 0.06f);
            background.raycastTarget = false;

            if (boxSprite != null)
            {
                background.sprite = boxSprite;
                background.type = Image.Type.Sliced;
            }

            RectTransform rule =
                DeviceConsoleStyle.CreateRect("validation_rule", details);

            rule.anchorMin = new Vector2(0.0f, 1.0f);
            rule.anchorMax = new Vector2(1.0f, 1.0f);
            rule.pivot = new Vector2(0.5f, 1.0f);
            rule.anchoredPosition = new Vector2(0.0f, -274.0f);
            rule.sizeDelta = new Vector2(0.0f, 2.0f);

            Image ruleImage = rule.gameObject.AddComponent<Image>();
            ruleImage.color = new Color(0.0f, 0.0f, 0.0f, 0.35f);
            ruleImage.raycastTarget = false;

            validationScroll =
                scrollRectTransform.gameObject.AddComponent<ScrollRect>();
            validationScroll.horizontal = false;
            validationScroll.vertical = true;
            validationScroll.movementType = ScrollRect.MovementType.Clamped;
            validationScroll.scrollSensitivity = 30.0f;

            RectTransform viewport =
                DeviceConsoleStyle.CreateRect("viewport", scrollRectTransform);

            DeviceConsoleStyle.Stretch(viewport);
            viewport.offsetMin = new Vector2(6.0f, 4.0f);
            viewport.offsetMax = new Vector2(-6.0f, -4.0f);
            viewport.gameObject.AddComponent<RectMask2D>();

            Image viewportHit = viewport.gameObject.AddComponent<Image>();
            viewportHit.color = new Color(0.0f, 0.0f, 0.0f, 0.0f);
            viewportHit.raycastTarget = true;

            validationContent =
                DeviceConsoleStyle.CreateRect("content", viewport);

            validationContent.anchorMin = new Vector2(0.0f, 1.0f);
            validationContent.anchorMax = new Vector2(1.0f, 1.0f);
            validationContent.pivot = new Vector2(0.5f, 1.0f);
            validationContent.anchoredPosition = Vector2.zero;
            validationContent.sizeDelta = Vector2.zero;

            VerticalLayoutGroup layout =
                validationContent.gameObject.AddComponent<VerticalLayoutGroup>();

            layout.spacing = 2.0f;
            layout.padding = new RectOffset(0, 0, 0, 0);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            ContentSizeFitter fitter =
                validationContent.gameObject.AddComponent<ContentSizeFitter>();

            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            validationScroll.viewport = viewport;
            validationScroll.content = validationContent;
        }

        private void RefreshValidationUi(
            PrintJobValidationResult result,
            Printer printer)
        {
            if (validationContent == null)
            {
                return;
            }

            System.Text.StringBuilder signature = new System.Text.StringBuilder();
            PrinterJob statusJob = FindStatusJob(printer);
            PrintJobRequest jobRequest = FindJobRequest(printer, statusJob);
            EstimateView jobEstimate = CreateJobEstimateView(
                jobRequest,
                printer,
                statusJob);

            if (result != null)
            {
                signature.Append("EST:")
                    .Append(result.HasEstimate ? '1' : '0')
                    .Append(':').Append(result.EstimatedSeconds)
                    .Append(':').Append(result.EstimatedFilamentMeters)
                    .Append(':').Append(result.EstimatedRealSeconds)
                    .Append(':').Append(result.EstimatedPreheatSeconds)
                    .Append(':').Append(result.EstimatedCoolingSeconds)
                    .Append(':').Append(result.EstimatedParkRealSeconds)
                    .Append(':').Append(result.AdditionalSupportsPrintSeconds)
                    .Append(':').Append(
                        result.AdditionalSupportsFilamentMeters)
                    .Append('|');
            }

            if (jobRequest != null)
            {
                signature.Append("JOB:")
                    .Append(jobRequest.EstimatedSeconds)
                    .Append(':').Append(jobRequest.EstimatedFilamentMeters)
                    .Append(':').Append(jobRequest.EstimatedPreheatSeconds)
                    .Append(':').Append(jobRequest.EstimatedCoolingSeconds)
                    .Append(':').Append(jobRequest.EstimatedParkRealSeconds)
                    .Append(':').Append(
                        jobRequest.AdditionalSupportsPrintSeconds)
                    .Append(':').Append(
                        jobRequest.AdditionalSupportsFilamentMeters)
                    .Append(':').Append(jobRequest.QualityMin)
                    .Append(':').Append(jobRequest.QualityMax)
                    .Append(':').Append(jobRequest.QualityCap)
                    .Append('|');
            }

            if (printer != null)
            {
                signature.Append("STATE:")
                    .Append(printer.OperationalState)
                    .Append('|');

                signature.Append("SIM:")
                    .Append(printer.SimulationSpeedMultiplier)
                    .Append('|');

                if (printer.HasPendingJob)
                {
                    signature.Append("PENDING|");
                }

                if (printer.HasPartialPrint)
                {
                    signature.Append("PARTIAL|");
                }

                if (printer.HasCompletedPrint)
                {
                    signature.Append("COMPLETED|");
                }

                signature.Append("CAL:")
                    .Append(printer.CalibrationWarningText)
                    .Append('|');

                signature.Append("POWER:")
                    .Append(printer.HasPower ? '1' : '0')
                    .Append(printer.PowerStatusText)
                    .Append('|');

                signature.Append("ENCL:")
                    .Append(printer.HasEnclosure ? '1' : '0')
                    .Append(statusJob != null && statusJob.StartedWithEnclosure
                        ? '1'
                        : '0')
                    .Append(statusJob != null && statusJob.EnclosureBonusLost
                        ? '1'
                        : '0')
                    .Append(statusJob != null && statusJob.EnclosureBonusRetained
                        ? '1'
                        : '0')
                    .Append(statusJob != null && statusJob.EnclosureOutcomeLatched
                        ? '1'
                        : '0')
                    .Append('|');

                if (printer.DockedEnclosure != null)
                {
                    signature.Append("DOORS:")
                        .Append(printer.DockedEnclosure.AreDoorsClosed)
                        .Append('|');
                }
            }

            for (int i = 0; i < result.Errors.Count; i++)
            {
                signature.Append("E:").Append(result.Errors[i]).Append('|');
            }

            for (int i = 0; i < result.Warnings.Count; i++)
            {
                signature.Append("W:").Append(result.Warnings[i]).Append('|');
            }

            string current = signature.ToString();

            if (current == lastValidationUiSignature)
            {
                return;
            }

            lastValidationUiSignature = current;

            for (int i = validationContent.childCount - 1; i >= 0; i--)
            {
                GameObject child = validationContent.GetChild(i).gameObject;
                child.SetActive(false);
                Object.Destroy(child);
            }

            if (printer != null && printer.HasPendingJob)
            {
                CreateValidationRow(
                    "Starting print...",
                    DeviceConsoleStyle.TextMuted);

                if (!printer.HasPower &&
                    !string.IsNullOrEmpty(printer.PowerBlockReason))
                {
                    CreateValidationRow(
                        $"- {printer.PowerBlockReason}",
                        DeviceConsoleStyle.Text);
                }

                CreateCalibrationWarningRow(printer);
            }
            else if (printer != null && printer.OperationalState ==
                PrinterOperationalState.Calibrating)
            {
                CreateValidationRow(
                    "Calibration in progress.",
                    DeviceConsoleStyle.TextMuted);
            }
            else if (printer != null && printer.IsPrintActive)
            {
                CreateValidationRow(
                    "Print in progress.",
                    DeviceConsoleStyle.TextMuted);

                if (!printer.HasPower)
                {
                    CreateValidationRow(
                        "- Power lost; the printer is paused until power returns.",
                        DeviceConsoleStyle.Text);
                }

                CreateCalibrationWarningRow(printer);
            }
            else if (printer != null && printer.HasPartialPrint)
            {
                CreateValidationRow(
                    "Unfinished print on the bed from a hard stop.",
                    DeviceConsoleStyle.Text);
                CreateValidationRow(
                    "Remove it before starting another job. The capped " +
                    "final-material surface is ready.",
                    DeviceConsoleStyle.TextMuted);
                CreateCalibrationWarningRow(printer);
            }
            else if (printer != null && printer.HasCompletedPrint)
            {
                CreateValidationRow(
                    "Print finished. Remove it from the bed before starting another job.",
                    DeviceConsoleStyle.Text);
                CreateCalibrationWarningRow(printer);
            }
            else if (result.Errors.Count > 0)
            {
                for (int i = 0; i < result.Errors.Count; i++)
                {
                    CreateValidationRow(
                        $"- {result.Errors[i]}",
                        DeviceConsoleStyle.Text);
                }

                for (int i = 0; i < result.Warnings.Count; i++)
                {
                    CreateValidationRow(
                        $"- {result.Warnings[i]}",
                        DeviceConsoleStyle.TextMuted);
                }
            }
            else if (result.Warnings.Count > 0)
            {
                for (int i = 0; i < result.Warnings.Count; i++)
                {
                    CreateValidationRow(
                        $"- {result.Warnings[i]}",
                        DeviceConsoleStyle.TextMuted);
                }
            }
            else
            {
                CreateValidationRow(
                    "Ready to print.",
                    DeviceConsoleStyle.TextMuted);
            }

            if (printer != null &&
                printer.DockedEnclosure != null &&
                !printer.DockedEnclosure.AreDoorsClosed &&
                (printer.HasPendingJob ||
                 printer.IsPrintActive ||
                 printer.HasPartialPrint ||
                 printer.HasCompletedPrint))
            {
                CreateValidationRow(
                    $"- {printer.DockedEnclosure.DoorWarning}",
                    DeviceConsoleStyle.Text);
            }

            if (jobEstimate != null)
            {
                CreateEstimateBreakdownRow(jobEstimate, printer);
                CreateSupportsEstimateRow(jobEstimate, printer);
            }
            else if (printer != null &&
                printer.OperationalState == PrinterOperationalState.Idle &&
                !printer.IsBusy)
            {
                EstimateView preview = CreatePreviewEstimateView(result);
                CreateEstimateBreakdownRow(preview, printer);
                CreateSupportsEstimateRow(preview, printer);
            }

            if (printer != null)
            {
                CreateEnclosureStatusRow(printer, statusJob);
            }

            if (validationScroll != null)
            {
                Canvas.ForceUpdateCanvases();
                validationScroll.verticalNormalizedPosition = 1.0f;
            }
        }

        private void CreateEnclosureStatusRow(
            Printer printer,
            PrinterJob job)
        {
            if (printer == null)
            {
                return;
            }

            bool installed = printer.HasEnclosure;
            float bonus = PrintQualityEstimator.EnclosureQualityBonus;
            float penalty = PrintQualityEstimator.NoEnclosurePenalty;
            string text;

            if (job == null)
            {
                if (printer.HasPendingJob)
                {
                    text = installed
                        ? $"Enclosure: installed (bonus applies if kept " +
                            $"installed, +{bonus:0})"
                        : $"Enclosure: not installed (job starts without " +
                            $"bonus, -{penalty:0})";
                }
                else
                {
                    text = installed
                        ? $"Enclosure: installed (+{bonus:0} quality bonus)"
                        : $"Enclosure: not installed (no +{bonus:0} bonus; " +
                            $"-{penalty:0} quality)";
                }
            }
            else
            {
                bool bonusKept = KeepsEnclosure(printer, job);

                if (bonusKept)
                {
                    text = $"Enclosure: bonus kept (+{bonus:0} quality for " +
                        "this job)";
                }
                else if (job.StartedWithEnclosure)
                {
                    text = $"Enclosure: bonus lost after removal " +
                        $"(-{penalty:0} quality)";
                }
                else if (installed)
                {
                    text = $"Enclosure: installed after start (no bonus " +
                        $"this job, -{penalty:0})";
                }
                else
                {
                    text = $"Enclosure: not installed (no bonus this job, " +
                        $"-{penalty:0})";
                }
            }

            CreateValidationRow(text, DeviceConsoleStyle.TextMuted);
        }

        private void CreateCalibrationWarningRow(Printer printer)
        {
            if (printer == null ||
                string.IsNullOrEmpty(printer.CalibrationWarningText))
            {
                return;
            }

            CreateValidationRow(
                $"- {printer.CalibrationWarningText}",
                DeviceConsoleStyle.TextMuted);
        }

        private void CreateEstimateBreakdownRow(
            EstimateView estimate,
            Printer printer)
        {
            if (estimate == null ||
                estimate.PrintSeconds <= 0.0f ||
                printer == null)
            {
                return;
            }

            float multiplier = Mathf.Max(
                1.0f,
                printer.SimulationSpeedMultiplier);
            float preheat = estimate.PreheatSeconds / multiplier;
            float printing = estimate.PrintSeconds / multiplier;
            float cooling = estimate.CoolingSeconds / multiplier;
            float park = estimate.ParkSeconds;
            float real = estimate.RealSeconds(multiplier);

            if (real <= 0.0f)
            {
                return;
            }

            CreateValidationRow(
                $"At {multiplier:0}x: preheat {FormatElapsed(preheat)} + " +
                $"print {FormatElapsed(printing)} + " +
                $"cool {FormatElapsed(cooling)} + " +
                $"park {FormatElapsed(park)} ≈ " +
                $"{FormatElapsed(real)}.",
                DeviceConsoleStyle.TextMuted);
        }

        private void CreateSupportsEstimateRow(
            EstimateView estimate,
            Printer printer)
        {
            if (estimate == null ||
                estimate.SupportsPrintSeconds <= 0.5f)
            {
                return;
            }

            float multiplier = printer != null
                ? Mathf.Max(1.0f, printer.SimulationSpeedMultiplier)
                : 1.0f;
            float scaledSeconds = estimate.SupportsPrintSeconds / multiplier;
            string duration = FormatElapsed(estimate.SupportsPrintSeconds);
            string scaled = multiplier > 1.001f && scaledSeconds > 0.5f
                ? $" (+{FormatElapsed(scaledSeconds)} at {multiplier:0}x)"
                : string.Empty;
            string filament = estimate.SupportsFilamentMeters > 0.01f
                ? $" · +{estimate.SupportsFilamentMeters:0.0} m filament"
                : string.Empty;

            CreateValidationRow(
                $"Supports (included): +{duration} print " +
                $"at 1x{scaled}{filament}.",
                DeviceConsoleStyle.TextMuted);
        }

        private static EstimateView CreatePreviewEstimateView(
            PrintJobValidationResult result)
        {
            if (result == null || !result.HasEstimate)
            {
                return null;
            }

            return new EstimateView
            {
                PrintSeconds = result.EstimatedSeconds,
                FilamentMeters = result.EstimatedFilamentMeters,
                PreheatSeconds = result.EstimatedPreheatSeconds,
                CoolingSeconds = result.EstimatedCoolingSeconds,
                ParkSeconds = result.EstimatedParkRealSeconds,
                SupportsPrintSeconds = result.AdditionalSupportsPrintSeconds,
                SupportsFilamentMeters =
                    result.AdditionalSupportsFilamentMeters,
                QualityMin = result.EstimatedQualityMin,
                QualityMax = result.EstimatedQualityMax,
            };
        }

        private static EstimateView CreateJobEstimateView(
            PrintJobRequest request,
            Printer printer,
            PrinterJob job)
        {
            if (request == null || request.EstimatedSeconds <= 0.0f)
            {
                return null;
            }

            bool enclosing = KeepsEnclosure(printer, job);

            return new EstimateView
            {
                PrintSeconds = request.EstimatedSeconds,
                FilamentMeters = request.EstimatedFilamentMeters,
                PreheatSeconds = request.EstimatedPreheatSeconds,
                CoolingSeconds = request.EstimatedCoolingSeconds,
                ParkSeconds = request.EstimatedParkRealSeconds,
                SupportsPrintSeconds = request.AdditionalSupportsPrintSeconds,
                SupportsFilamentMeters =
                    request.AdditionalSupportsFilamentMeters,
                QualityMin = PrintQualityEstimator.ApplyEnclosure(
                    request.QualityMin,
                    request.QualityCap,
                    enclosing),
                QualityMax = PrintQualityEstimator.ApplyEnclosure(
                    request.QualityMax,
                    request.QualityCap,
                    enclosing),
            };
        }

        private static bool KeepsEnclosure(Printer printer, PrinterJob job)
        {
            if (job != null)
            {
                return job.EnclosureOutcomeLatched
                    ? job.EnclosureBonusRetained
                    : job.StartedWithEnclosure && !job.EnclosureBonusLost;
            }

            return printer != null && printer.HasEnclosure;
        }

        private static string FormatElapsed(float seconds)
        {
            return seconds <= 0.01f
                ? "0 s"
                : FormatDuration(seconds);
        }

        private static PrinterJob FindStatusJob(Printer printer)
        {
            if (printer == null)
            {
                return null;
            }

            if (printer.ActiveJob != null)
            {
                return printer.ActiveJob;
            }

            if (printer.PartialJob != null)
            {
                return printer.PartialJob;
            }

            return printer.CompletedJob;
        }

        private static PrintJobRequest FindJobRequest(
            Printer printer,
            PrinterJob statusJob)
        {
            if (statusJob != null)
            {
                return statusJob.Request;
            }

            return printer != null ? printer.PendingJob : null;
        }

        private void CreateValidationRow(string text, Color color)
        {
            TextMeshProUGUI row = DeviceConsoleStyle.CreateText(
                "validation_row",
                validationContent,
                text,
                DeviceConsoleStyle.FontSmall,
                TextAlignmentOptions.TopLeft,
                color,
                font);

            row.textWrappingMode = TextWrappingModes.Normal;
            row.overflowMode = TextOverflowModes.Overflow;

            LayoutElement layout = row.gameObject.AddComponent<LayoutElement>();
            layout.flexibleWidth = 1.0f;
        }

        private static string FormatEstimateTime(
            float printSeconds,
            float estimatedRealSeconds,
            float simulationMultiplier)
        {
            if (printSeconds <= 0.0f)
            {
                return "--";
            }

            string print = FormatDuration(printSeconds);

            if (estimatedRealSeconds <= 0.0f)
            {
                return print;
            }

            // The baked print phase is real time at 1x. When SIM SPEED is
            // active, spell that out so the smaller job timer cannot be
            // mistaken for the print phase itself.
            string printLabel = simulationMultiplier > 1.001f
                ? $"{print} at 1x"
                : print;

            return $"~{FormatDuration(estimatedRealSeconds)} job " +
                $"({printLabel} print)";
        }

        private static string FormatDuration(float seconds)
        {
            if (seconds <= 0.0f)
            {
                return "--";
            }

            int totalSeconds = Mathf.Max(1, Mathf.CeilToInt(seconds));
            int hours = totalSeconds / 3600;
            int minutes = totalSeconds % 3600 / 60;
            int remainingSeconds = totalSeconds % 60;

            if (hours > 0)
            {
                return minutes > 0
                    ? $"{hours} h {minutes} min"
                    : $"{hours} h";
            }

            if (minutes > 0)
            {
                return remainingSeconds > 0
                    ? $"{minutes} min {remainingSeconds} s"
                    : $"{minutes} min";
            }

            return $"{remainingSeconds} s";
        }
    }
}
