#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace SmartParking.Addons.EditorTools
{
    /// <summary>
    /// Editor-only builder that re-lays-out HUDDashboard/Dashboard_Canvas/SidebarRight into a
    /// dark digital-twin style panel and wires ParkingSidebarController, CameraPresetController
    /// and the world-space tooltips. It never edits the core scripts; existing TMP objects that
    /// DashboardExtraUI references (Clock_Text, Percent_Text, GateIn_Text, GateOut_Text) are reused.
    /// Safe to run more than once: Tools > Smart Parking > Rebuild Sidebar HUD.
    /// </summary>
    public static class SidebarRightBuilder
    {
        private const string SpritePath = "Assets/Scripts/Addons/UI/RoundedRect.png";
        private const float SpriteRadius = 16f;

        // Bento palette: navy container, white cards, Royal Blue hero, Bright Yellow highlights
        private static readonly Color PanelBg = Hex("FFFFFF");
        private static readonly Color FrameBorder = Hex("CBD5E1");
        private static readonly Color CardBorder = Hex("E2E8F0");
        private static readonly Color SoftBlue = Hex("EFF6FF");
        private static readonly Color CardBg = Hex("F8FAFC");
        private static readonly Color InnerBg = Hex("F1F5F9");
        private static readonly Color TrackBg = Hex("E2E8F0");
        private static readonly Color TextMain = Hex("F8FAFC");
        private static readonly Color TextMuted = Hex("94A3B8");
        private static readonly Color Ink = Hex("0F172A");
        private static readonly Color InkMuted = Hex("475569");
        private static readonly Color Blue = Hex("0035AD");
        private static readonly Color Yellow = Hex("F4E11B");
        private static readonly Color Amber = Hex("F59E0B");
        private static readonly Color Danger = Hex("EF4444");
        private static readonly Color NavyChip = Hex("1E293B");
        private static readonly Color OnBlueChip = new Color(1f, 1f, 1f, 0.14f);
        private static readonly Color OnBlueMuted = new Color(1f, 1f, 1f, 0.75f);
        private static readonly Color Green = new Color(0.133f, 0.773f, 0.369f, 1f);
        private static readonly Color Red = new Color(0.937f, 0.267f, 0.267f, 1f);
        private static readonly Color Accent = Hex("0035AD");
        private static readonly Color TooltipBg = Hex("0035AD", 240f / 255f);
        private static readonly Color TooltipBorder = Hex("F4E11B");
        private static readonly Color TooltipText = Hex("FFFFFF");
        private const string RingPath = "Assets/Scripts/Addons/UI/RoundedRing.png";

        private static readonly string[] Reused =
        {
            "DashboardTitle", "Clock_Text", "Percent_Text",
            "Text_Available", "Text_Occupied", "Text_Total",
            "Data_Available", "Data_Occupied", "Data_Total",
            "Status_Dot", "Status_Text", "GateIn_Text", "GateOut_Text"
        };

        private static Sprite _sprite;

        [MenuItem("Tools/Smart Parking/Rebuild Sidebar HUD")]
        public static void Build()
        {
            GameObject hud = FindRoot("HUDDashboard");
            if (hud == null) { Debug.LogError("[SidebarRightBuilder] HUDDashboard tidak ditemukan."); return; }
            Transform canvas = hud.transform.Find("Dashboard_Canvas");
            RectTransform sidebar = (RectTransform)canvas.Find("SidebarRight");
            RectTransform header = (RectTransform)sidebar.Find("Header_Group");
            RectTransform main = (RectTransform)sidebar.Find("MainPanel");

            _sprite = GetRoundedSprite();

            // ---------- stash reused objects, clear generated children ----------
            var stash = NewUI("_Stash", sidebar);
            var r = new Dictionary<string, RectTransform>();
            foreach (string n in Reused)
            {
                Transform t = FindDeep(sidebar, n);
                if (t == null) { Debug.LogError("[SidebarRightBuilder] Missing " + n); return; }
                t.SetParent(stash, false);
                r[n] = (RectTransform)t;
            }
            ClearChildren(header);
            ClearChildren(main);

            // ---------- SidebarRight root ----------
            sidebar.anchorMin = new Vector2(1, 1);
            sidebar.anchorMax = new Vector2(1, 1);
            sidebar.pivot = new Vector2(1, 1);
            sidebar.anchoredPosition = new Vector2(-20, -20);
            sidebar.sizeDelta = new Vector2(440, 600);
            StyleImage(sidebar.GetComponent<Image>(), PanelBg, 16);
            var outline = sidebar.GetComponent<Outline>();
            if (outline != null) outline.enabled = false; // replaced by a crisp ring border
            AddBorder(sidebar, CardBorder, 16);
            var sVlg = sidebar.GetComponent<VerticalLayoutGroup>();
            ConfigVLG(sVlg, 16, 16, 16, 16, 12);
            var sFit = GetOrAdd<ContentSizeFitter>(sidebar.gameObject);
            sFit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            sFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // ---------- Header ----------
            var hImg = header.GetComponent<Image>();
            if (hImg != null) hImg.enabled = false;
            var hLe = GetOrAdd<LayoutElement>(header.gameObject);
            ResetLE(hLe);
            ConfigVLG(GetOrAdd<VerticalLayoutGroup>(header.gameObject), 0, 0, 0, 0, 4);

            var titleRow = NewUI("TitleRow", header);
            ConfigHLG(titleRow.gameObject.AddComponent<HorizontalLayoutGroup>(), 8, TextAnchor.MiddleLeft, false);
            LE(titleRow, -1, 34);

            var title = r["DashboardTitle"];
            title.SetParent(titleRow, false);
            StyleText(title, "SMART PARKING MONITORING", 20, Blue, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
            Tmp(title).characterSpacing = 0.5f;
            LE(title, -1, -1, 1);


            var minBtn = NewUI("Btn_Minimize", titleRow);
            var minImg = AddImage(minBtn, SoftBlue, 8);
            minImg.raycastTarget = true;
            LE(minBtn, 32, 32);
            GetLE(minBtn).minWidth = 32;
            var btn = minBtn.gameObject.AddComponent<Button>();
            btn.targetGraphic = minImg;
            btn.colors = HoverColors();
            var minus = NewUI("MinusBar", minBtn);
            Center(minus, 14, 2); AddImage(minus, Blue, 0);
            var plus = NewUI("PlusBar", minBtn);
            Center(plus, 2, 14); AddImage(plus, Blue, 0);
            plus.gameObject.SetActive(false);

            // thin Bright Yellow accent line under the title
            var accentRow = NewUI("AccentRow", header);
            ConfigHLG(accentRow.gameObject.AddComponent<HorizontalLayoutGroup>(), 0, TextAnchor.MiddleLeft, false);
            var accent = NewUI("AccentBar", accentRow);
            AddImage(accent, Yellow, 2);
            LE(accent, 64, 4);
            GetLE(accent).minWidth = 64;

            var subRow = NewUI("SubRow", header);
            ConfigHLG(subRow.gameObject.AddComponent<HorizontalLayoutGroup>(), 6, TextAnchor.MiddleLeft, false);
            var subtitle = NewText("Subtitle", subRow, "Digital twin · Area Parkir PENS", 12, InkMuted, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            LE(subtitle, -1, -1, 1);
            var summary = NewText("CollapsedSummary", subRow, "0% | 0/10", 14, Blue, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
            summary.gameObject.SetActive(false);

            var clockRow = NewUI("ClockRow", header);
            ConfigHLG(clockRow.gameObject.AddComponent<HorizontalLayoutGroup>(), 6, TextAnchor.MiddleLeft, false);
            var clock = r["Clock_Text"];
            clock.SetParent(clockRow, false);
            StyleText(clock, "-- --- ---- | --:--:--", 14, Ink, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
            LE(clock, -1, 22, 1);
            // Bright Yellow status chip: blue dot + dark label
            var chip = NewUI("StatusChip", clockRow);
            AddImage(chip, Yellow, 11);
            var chipH = chip.gameObject.AddComponent<HorizontalLayoutGroup>();
            ConfigHLG(chipH, 6, TextAnchor.MiddleCenter, false);
            chipH.padding = new RectOffset(10, 12, 4, 4);
            var dot = r["Status_Dot"];
            dot.SetParent(chip, false);
            StyleImage(dot.GetComponent<Image>(), Blue, 5);
            LE(dot, 10, 10);
            GetLE(dot).minWidth = 10;
            var status = r["Status_Text"];
            status.SetParent(chip, false);
            StyleText(status, "SIMULASI AKTIF", 12, Ink, FontStyles.Bold, TextAlignmentOptions.MidlineRight);

            var divider = NewUI("Divider", header);
            AddImage(divider, CardBorder, 0);
            LE(divider, -1, 1);

            // ---------- Body (MainPanel = mask, BodyContent = layout) ----------
            var mVlg = main.GetComponent<VerticalLayoutGroup>();
            if (mVlg != null) Object.DestroyImmediate(mVlg);
            var mImg = main.GetComponent<Image>();
            if (mImg != null) mImg.enabled = false;
            GetOrAdd<RectMask2D>(main.gameObject);
            var mLe = GetOrAdd<LayoutElement>(main.gameObject);
            ResetLE(mLe);

            var body = NewUI("BodyContent", main);
            body.anchorMin = new Vector2(0, 1);
            body.anchorMax = new Vector2(1, 1);
            body.pivot = new Vector2(0.5f, 1);
            body.anchoredPosition = Vector2.zero;
            body.sizeDelta = Vector2.zero;
            ConfigVLG(body.gameObject.AddComponent<VerticalLayoutGroup>(), 0, 0, 0, 0, 10);
            var bFit = body.gameObject.AddComponent<ContentSizeFitter>();
            bFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Hero card
            var hero = Card("HeroCard", body, Blue);
            SectionLabel(hero, "OKUPANSI PARKIR", OnBlueMuted);
            var heroRow = NewUI("HeroRow", hero);
            ConfigHLG(heroRow.gameObject.AddComponent<HorizontalLayoutGroup>(), 10, TextAnchor.MiddleLeft, false);
            LE(heroRow, -1, 50);
            var pct = r["Percent_Text"];
            pct.SetParent(heroRow, false);
            StyleText(pct, "0%", 38, TextMain, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
            LE(pct, -1, 50, 1);
            var pill = NewUI("StatusPill", heroRow);
            var pillImg = AddImage(pill, Yellow, 15);
            LE(pill, 116, 30);
            GetLE(pill).minWidth = 116;
            var pillText = NewText("StatusPill_Text", pill, "LENGANG", 13, Ink, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(pillText);
            Object.DestroyImmediate(GetLE(pillText));
            Tmp(pillText).characterSpacing = 1.5f;

            Image heroFillImg;
            var heroFill = Bar("HeroProgress", hero, 10, out heroFillImg, new Color(1f, 1f, 1f, 0.2f));

            var stats = NewUI("StatsRow", hero);
            ConfigHLG(stats.gameObject.AddComponent<HorizontalLayoutGroup>(), 8, TextAnchor.MiddleCenter, true);
            StatCol(stats, "Col_Available", r["Data_Available"], r["Text_Available"], "AVAILABLE", OnBlueChip, Color.white, OnBlueMuted);
            StatCol(stats, "Col_Occupied", r["Data_Occupied"], r["Text_Occupied"], "OCCUPIED", Yellow, Blue, Blue);
            StatCol(stats, "Col_Total", r["Data_Total"], r["Text_Total"], "TOTAL", OnBlueChip, Color.white, OnBlueMuted);

            // Blocks card
            var blocksCard = Card("BlocksCard", body);
            SectionLabel(blocksCard, "BREAKDOWN PER BLOK");
            TMP_Text countA, countB;
            Image fillAImg, fillBImg;
            var fillA = BlockRow(blocksCard, "BlockRow_A", "Blok A", "(A1–A" + SlotsPerBlock + ")", out countA, out fillAImg);
            var fillB = BlockRow(blocksCard, "BlockRow_B", "Blok B", "(B1–B" + SlotsPerBlock + ")", out countB, out fillBImg);

            // Gates card
            var gatesCard = Card("GatesCard", body);
            SectionLabel(gatesCard, "STATUS GERBANG");
            var gateRow = NewUI("GateRow", gatesCard);
            ConfigHLG(gateRow.gameObject.AddComponent<HorizontalLayoutGroup>(), 8, TextAnchor.MiddleCenter, true);
            Image gateInBadge = GateBadge(gateRow, "GateInBadge", r["GateIn_Text"], "GATE IN");
            Image gateOutBadge = GateBadge(gateRow, "GateOutBadge", r["GateOut_Text"], "GATE OUT");

            // Mode simulasi card
            var modeCard = Card("ModeCard", body);
            SectionLabel(modeCard, "MODE SIMULASI");
            var seg = NewUI("ModeSegment", modeCard);
            AddImage(seg, SoftBlue, 10);
            ConfigHLG(seg.gameObject.AddComponent<HorizontalLayoutGroup>(), 4, TextAnchor.MiddleCenter, true);
            seg.GetComponent<HorizontalLayoutGroup>().padding = new RectOffset(4, 4, 4, 4);
            LE(seg, -1, 44);
            Image autoImg, manualImg; TMP_Text autoLbl, manualLbl;
            // MANUAL on the left (default), OTOMATIS on the right
            var manualBtn = PillButton(seg, "Btn_ModeManual", "MANUAL", 36, Blue, out manualImg, out manualLbl);
            var autoBtn = PillButton(seg, "Btn_ModeAuto", "OTOMATIS", 36, new Color(0, 0, 0, 0), out autoImg, out autoLbl);
            manualLbl.color = Color.white;
            autoLbl.color = Ink;

            var manualRow = NewUI("ManualControls", modeCard);
            ConfigVLG(manualRow.gameObject.AddComponent<VerticalLayoutGroup>(), 0, 0, 0, 0, 8);
            NewText("Hint", manualRow, "Kontrol palang manual (tombol I / O = mobil masuk / keluar)", 12, InkMuted, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            var manualBtns = NewUI("GateButtons", manualRow);
            ConfigHLG(manualBtns.gameObject.AddComponent<HorizontalLayoutGroup>(), 8, TextAnchor.MiddleCenter, true);
            Image gInImg, gOutImg; TMP_Text gInLbl, gOutLbl;
            var gInBtn = PillButton(manualBtns, "Btn_GateInToggle", "BUKA GATE IN", 40, Blue, out gInImg, out gInLbl);
            var gOutBtn = PillButton(manualBtns, "Btn_GateOutToggle", "BUKA GATE OUT", 40, Blue, out gOutImg, out gOutLbl);
            manualRow.gameObject.SetActive(true); // default mode = MANUAL

            var mode = GetOrAdd<SimulationModeController>(modeCard.gameObject);
            var mso = new SerializedObject(mode);
            mso.FindProperty("simulator").objectReferenceValue = Object.FindObjectOfType<ParkingTrafficSimulator>();
            mso.FindProperty("autoButton").objectReferenceValue = autoBtn;
            mso.FindProperty("manualButton").objectReferenceValue = manualBtn;
            mso.FindProperty("autoImage").objectReferenceValue = autoImg;
            mso.FindProperty("manualImage").objectReferenceValue = manualImg;
            mso.FindProperty("autoLabel").objectReferenceValue = autoLbl;
            mso.FindProperty("manualLabel").objectReferenceValue = manualLbl;
            mso.FindProperty("manualControls").objectReferenceValue = manualRow.gameObject;
            mso.FindProperty("gateInButton").objectReferenceValue = gInBtn;
            mso.FindProperty("gateOutButton").objectReferenceValue = gOutBtn;
            mso.FindProperty("gateInButtonImage").objectReferenceValue = gInImg;
            mso.FindProperty("gateOutButtonImage").objectReferenceValue = gOutImg;
            mso.FindProperty("gateInButtonLabel").objectReferenceValue = gInLbl;
            mso.FindProperty("gateOutButtonLabel").objectReferenceValue = gOutLbl;
            mso.FindProperty("accentColor").colorValue = Blue;
            mso.FindProperty("idleColor").colorValue = new Color(0, 0, 0, 0);
            mso.FindProperty("activeTextColor").colorValue = Color.white;
            mso.FindProperty("idleTextColor").colorValue = Ink;
            mso.FindProperty("openColor").colorValue = Yellow;
            mso.FindProperty("openLabelColor").colorValue = Blue;
            mso.FindProperty("buttonColor").colorValue = Blue;
            mso.FindProperty("startMode").enumValueIndex = (int)SimulationModeController.Mode.Manual;
            mso.ApplyModifiedProperties();

            // Re-link the serial bridge to the freshly built controller.
            var bridge = Object.FindObjectOfType<HardwareGateBridge>(true);
            if (bridge != null)
            {
                var bso = new SerializedObject(bridge);
                bso.FindProperty("modeController").objectReferenceValue = mode;
                bso.ApplyModifiedProperties();
            }

            Object.DestroyImmediate(stash.gameObject);

            LayoutRebuilder.ForceRebuildLayoutImmediate(body);
            mLe.preferredHeight = LayoutUtility.GetPreferredHeight(body);
            LayoutRebuilder.ForceRebuildLayoutImmediate(sidebar);

            // ---------- Wire ParkingSidebarController ----------
            var ctrl = GetOrAdd<ParkingSidebarController>(sidebar.gameObject);
            var so = new SerializedObject(ctrl);
            so.FindProperty("bodyRoot").objectReferenceValue = main;
            so.FindProperty("bodyContent").objectReferenceValue = body;
            so.FindProperty("bodyLayout").objectReferenceValue = mLe;
            so.FindProperty("minimizeButton").objectReferenceValue = btn;
            so.FindProperty("plusBar").objectReferenceValue = plus.gameObject;
            so.FindProperty("collapsedSummaryText").objectReferenceValue = Tmp(summary);
            so.FindProperty("clockText").objectReferenceValue = Tmp(clock);
            so.FindProperty("percentText").objectReferenceValue = Tmp(pct);
            so.FindProperty("statusPillImage").objectReferenceValue = pillImg;
            so.FindProperty("statusPillText").objectReferenceValue = Tmp(pillText);
            so.FindProperty("heroFill").objectReferenceValue = heroFill;
            so.FindProperty("heroFillImage").objectReferenceValue = heroFillImg;
            so.FindProperty("availableText").objectReferenceValue = Tmp(r["Data_Available"]);
            so.FindProperty("occupiedText").objectReferenceValue = Tmp(r["Data_Occupied"]);
            so.FindProperty("totalText").objectReferenceValue = Tmp(r["Data_Total"]);
            var blocks = so.FindProperty("blocks");
            blocks.arraySize = 2;
            SetBlock(blocks.GetArrayElementAtIndex(0), "A", countA, fillA, fillAImg);
            SetBlock(blocks.GetArrayElementAtIndex(1), "B", countB, fillB, fillBImg);
            so.FindProperty("gateInText").objectReferenceValue = Tmp(r["GateIn_Text"]);
            so.FindProperty("gateOutText").objectReferenceValue = Tmp(r["GateOut_Text"]);
            so.FindProperty("gateInBadge").objectReferenceValue = gateInBadge;
            so.FindProperty("gateOutBadge").objectReferenceValue = gateOutBadge;
            so.FindProperty("connectionDot").objectReferenceValue = dot.GetComponent<Image>();
            so.FindProperty("connectionText").objectReferenceValue = Tmp(status);
            so.FindProperty("lowColor").colorValue = Yellow;
            so.FindProperty("midColor").colorValue = Amber;
            so.FindProperty("highColor").colorValue = Danger;
            so.FindProperty("mutedColor").colorValue = InkMuted;
            so.FindProperty("connectionOkColor").colorValue = Blue;
            so.FindProperty("connectionTextColor").colorValue = Ink;
            so.FindProperty("tintCollapsedSummary").boolValue = false;
            so.FindProperty("pillTextColor").colorValue = Ink;
            so.FindProperty("colorizeBlockText").boolValue = false;
            so.FindProperty("gateOpenBg").colorValue = Yellow;
            so.FindProperty("gateOpenText").colorValue = Blue;
            so.FindProperty("gateClosedBg").colorValue = TrackBg;
            so.FindProperty("gateClosedText").colorValue = Ink;
            so.ApplyModifiedProperties();

            StyleCameraBar(canvas);
            StyleLocationBadge(canvas);
            BuildMiniMap(canvas);
            PlaceTooltips();

            EditorSceneManager.MarkSceneDirty(sidebar.gameObject.scene);
            Debug.Log("[SidebarRightBuilder] Sidebar HUD rebuilt.");
        }

        // ------------------------------------------------------------------ CameraBar

        private static void StyleCameraBar(Transform canvas)
        {
            var bar = canvas.Find("CameraBar") as RectTransform;
            if (bar == null) return;
            StyleImage(bar.GetComponent<Image>(), PanelBg, 14);
            AddBorder(bar, FrameBorder, 14);
            var hlg = bar.GetComponent<HorizontalLayoutGroup>();
            if (hlg != null) { hlg.padding = new RectOffset(6, 6, 6, 6); hlg.spacing = 6; }

            var ctrl = bar.GetComponent<CameraPresetController>();
            var so = new SerializedObject(ctrl);
            string[] btns = { "Btn_Overview", "Btn_GateIn", "Btn_Parking", "Btn_GateOut", "Btn_AutoTour" };
            string[] props = { "btnOverviewImage", "btnGateInImage", "btnParkingImage", "btnGateOutImage", "autoTourButtonImage" };
            for (int i = 0; i < btns.Length; i++)
            {
                var b = bar.Find(btns[i]);
                if (b == null) continue;
                var img = b.GetComponent<Image>();
                StyleImage(img, InnerBg, 10);
                img.raycastTarget = true;
                var button = b.GetComponent<Button>();
                if (button != null) button.colors = HoverColors();
                var label = b.GetComponentInChildren<TMP_Text>();
                if (label != null) { label.color = Ink; label.fontSize = 14; }
                so.FindProperty(props[i]).objectReferenceValue = img;
            }
            so.FindProperty("activePresetColor").colorValue = Blue;
            so.FindProperty("activeTourColor").colorValue = Yellow;
            so.FindProperty("inactiveTourColor").colorValue = InnerBg;
            so.FindProperty("activeLabelColor").colorValue = Color.white;
            so.FindProperty("inactiveLabelColor").colorValue = Ink;
            so.FindProperty("tourActiveLabelColor").colorValue = Blue;
            so.FindProperty("autoTourInterval").floatValue = 3.5f;
            so.FindProperty("orbitDuration").floatValue = 8f;
            so.ApplyModifiedProperties();
        }

        // ------------------------------------------------------------------ World tooltips

        private static void PlaceTooltips()
        {
            var gates = Object.FindObjectsOfType<GateController>();
            float roofTop = 0f;
            foreach (var mr in Object.FindObjectsOfType<MeshRenderer>())
            {
                if (mr.name == "Gate_Roof" || (mr.name == "Gate_Pillar" && mr.bounds.extents.x > 3f))
                    roofTop = Mathf.Max(roofTop, mr.bounds.max.y);
            }
            if (roofTop <= 0f) roofTop = 5f;
            var dots = new Dictionary<string, Image>();

            foreach (var tt in Object.FindObjectsOfType<BillboardTooltip>())
            {
                Transform t = tt.transform;
                Undo.RecordObject(t, "Place tooltip");
                Vector3 p = t.position;
                if (t.name == "Tooltip_GateIn" || t.name == "Tooltip_GateOut")
                {
                    bool isIn = t.name == "Tooltip_GateIn";
                    foreach (var g in gates)
                    {
                        if ((g.gateType == GateController.GateType.Entry_In) != isIn) continue;
                        // Spread the two gate badges apart (sensor x pushed outward) so they never overlap.
                        if (g.gateSensorRenderer != null) p.x = g.gateSensorRenderer.bounds.center.x * 1.3f;
                        p.z = g.transform.position.z;
                    }
                    p.y = roofTop + 1.3f;
                }
                else
                {
                    // Centre each block tooltip over its own slots and lift it above the canopy line.
                    string prefix = t.name.EndsWith("A") ? "A" : "B";
                    Vector3 sum = Vector3.zero; int n = 0;
                    foreach (var slot in Object.FindObjectsOfType<ParkingSlot>())
                    {
                        if (string.IsNullOrEmpty(slot.slotID) || !slot.slotID.StartsWith(prefix)) continue;
                        sum += slot.slotIndicatorRenderer != null ? slot.slotIndicatorRenderer.bounds.center : slot.transform.position;
                        n++;
                    }
                    if (n > 0) { p.x = sum.x / n; p.z = sum.z / n; }
                    p.y = roofTop + 2.6f;
                }
                t.position = p;

                Image dotImg = StyleTooltip(t);
                if (dotImg != null) dots[t.name] = dotImg;
            }

            var upd = Object.FindObjectOfType<DynamicTooltipUpdater>();
            if (upd != null)
            {
                var so = new SerializedObject(upd);
                Image d;
                if (dots.TryGetValue("Tooltip_GateIn", out d)) so.FindProperty("gateInDot").objectReferenceValue = d;
                if (dots.TryGetValue("Tooltip_GateOut", out d)) so.FindProperty("gateOutDot").objectReferenceValue = d;
                if (dots.TryGetValue("Tooltip_BlokA", out d)) so.FindProperty("blokADot").objectReferenceValue = d;
                if (dots.TryGetValue("Tooltip_BlokB", out d)) so.FindProperty("blokBDot").objectReferenceValue = d;
                so.FindProperty("neutralText").boolValue = true;
                so.FindProperty("textColor").colorValue = TooltipText;
                so.FindProperty("lowColor").colorValue = Yellow;
                so.FindProperty("midColor").colorValue = Amber;
                so.FindProperty("highColor").colorValue = Danger;
                so.ApplyModifiedProperties();
            }
        }

        /// Dark-mode tooltip: rounded #1A1C22 (a230) card, thin #2F3542 border, status dot + white label,
        /// sized by a HorizontalLayoutGroup + ContentSizeFitter so the text never touches the edges.
        private static Image StyleTooltip(Transform t)
        {
            var badge = t.Find("Badge") as RectTransform;
            if (badge == null) return null;
            TMP_Text label = badge.GetComponentInChildren<TMP_Text>(true);
            if (label == null) return null;
            var lrt = (RectTransform)label.transform;
            lrt.SetParent(badge, false);
            for (int i = badge.childCount - 1; i >= 0; i--)
            {
                var c = badge.GetChild(i);
                if (c != lrt) Undo.DestroyObjectImmediate(c.gameObject);
            }

            Undo.RecordObject(badge, "Tooltip");
            badge.anchorMin = badge.anchorMax = new Vector2(0.5f, 0.5f);
            badge.pivot = new Vector2(0.5f, 0.5f);
            badge.anchoredPosition = Vector2.zero;

            var bg = GetOrAdd<Image>(badge.gameObject);
            StyleImage(bg, TooltipBg, 14);
            bg.raycastTarget = false;

            var hlg = GetOrAdd<HorizontalLayoutGroup>(badge.gameObject);
            hlg.padding = new RectOffset(18, 22, 10, 10);
            hlg.spacing = 12;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            var fit = GetOrAdd<ContentSizeFitter>(badge.gameObject);
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var border = NewUI("Border", badge);
            border.SetAsFirstSibling();
            Stretch(border);
            var bimg = border.gameObject.AddComponent<Image>();
            bimg.sprite = GetRingSprite();
            bimg.type = Image.Type.Sliced;
            bimg.pixelsPerUnitMultiplier = SpriteRadius / 14f;
            bimg.color = TooltipBorder;
            bimg.raycastTarget = false;
            border.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            var dot = NewUI("StatusDot", badge);
            dot.SetSiblingIndex(1);
            var dotImg = AddImage(dot, Yellow, 8);
            var dle = dot.gameObject.AddComponent<LayoutElement>();
            dle.minWidth = dle.preferredWidth = 16;
            dle.minHeight = dle.preferredHeight = 16;

            lrt.SetAsLastSibling();
            var lle = lrt.GetComponent<LayoutElement>();
            if (lle != null) Undo.DestroyObjectImmediate(lle);
            Undo.RecordObject(label, "Tooltip label");
            label.enableAutoSizing = false;
            label.fontSize = 22;
            label.fontStyle = FontStyles.Bold;
            label.color = TooltipText;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Overflow;
            label.characterSpacing = 1f;
            label.margin = Vector4.zero;
            label.raycastTarget = false;

            LayoutRebuilder.ForceRebuildLayoutImmediate(badge);
            return dotImg;
        }

        // ------------------------------------------------------------------ LocationStatusBadge

        private static void StyleLocationBadge(Transform canvas)
        {
            var badge = canvas.Find("LocationStatusBadge") as RectTransform;
            if (badge == null) return;
            StyleImage(badge.GetComponent<Image>(), PanelBg, 14);
            AddBorder(badge, FrameBorder, 14);
            var title = badge.Find("TitleText");
            if (title != null) { var t = Tmp(title); t.color = Blue; t.fontStyle = FontStyles.Bold; }
            var status = badge.Find("StatusText");
            if (status != null) { var t = Tmp(status); t.color = InkMuted; }
        }

        // ------------------------------------------------------------------ MiniMap_TopLeft

        /// Active parking slots per block (A1-A4 / B1-B4). Counters in the HUD are dynamic; this only shapes the layout.
        private const int SlotsPerBlock = 4;
        private const float MapCellW = 92f, MapCellH = 40f, MapSpacingX = 22f, MapSpacingY = 10f;

        private static void BuildMiniMap(Transform canvas)
        {
            var old = canvas.Find("MiniMap_TopLeft");
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);

            var map = NewUI("MiniMap_TopLeft", canvas);
            map.anchorMin = map.anchorMax = new Vector2(0, 1);
            map.pivot = new Vector2(0, 1);
            map.anchoredPosition = new Vector2(20, -20);
            map.sizeDelta = new Vector2(266, 360);
            AddImage(map, PanelBg, 16);
            ConfigVLG(map.gameObject.AddComponent<VerticalLayoutGroup>(), 16, 16, 16, 16, 12);
            var fit = map.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var head = NewUI("Header", map);
            ConfigVLG(head.gameObject.AddComponent<VerticalLayoutGroup>(), 0, 0, 0, 0, 6);
            var title = NewText("Title", head, "PETA SLOT PARKIR", 15, Blue, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
            Tmp(title).characterSpacing = 1f;
            var sumRow = NewUI("SummaryRow", head);
            ConfigHLG(sumRow.gameObject.AddComponent<HorizontalLayoutGroup>(), 0, TextAnchor.MiddleLeft, false);
            var sumChip = NewUI("SummaryChip", sumRow);
            AddImage(sumChip, Yellow, 10);
            var sch = sumChip.gameObject.AddComponent<HorizontalLayoutGroup>();
            ConfigHLG(sch, 0, TextAnchor.MiddleCenter, false);
            sch.padding = new RectOffset(10, 10, 3, 3);
            var summary = NewText("Summary", sumChip, "0/" + (SlotsPerBlock * 2) + " TERISI", 12, Ink, FontStyles.Bold, TextAlignmentOptions.Center);

            // card body: white bento surface. Column headers (BLOK A | BLOK B) + a GridLayoutGroup with a
            // fixed column count of 2, so the slots form a symmetric 2 x SlotsPerBlock grid (A left, B right).
            var grid = NewUI("Grid", map);
            AddImage(grid, CardBg, 12);
            AddBorder(grid, CardBorder, 12);
            ConfigVLG(grid.gameObject.AddComponent<VerticalLayoutGroup>(), 14, 14, 14, 14, 10);

            var headRow = NewUI("ColumnHeaders", grid);
            ConfigHLG(headRow.gameObject.AddComponent<HorizontalLayoutGroup>(), MapSpacingX, TextAnchor.MiddleCenter, false);
            ColumnHeader(headRow, "BLOK A");
            ColumnHeader(headRow, "BLOK B");

            var slotGrid = NewUI("SlotGrid", grid);
            var glg = slotGrid.gameObject.AddComponent<GridLayoutGroup>();
            glg.cellSize = new Vector2(MapCellW, MapCellH);
            glg.spacing = new Vector2(MapSpacingX, MapSpacingY);
            glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            glg.constraintCount = 2;
            glg.startAxis = GridLayoutGroup.Axis.Horizontal;
            glg.childAlignment = TextAnchor.UpperCenter;
            var gle = slotGrid.gameObject.AddComponent<LayoutElement>();
            gle.minWidth = gle.preferredWidth = MapCellW * 2 + MapSpacingX;
            gle.minHeight = gle.preferredHeight = MapCellH * SlotsPerBlock + MapSpacingY * (SlotsPerBlock - 1);

            // driving aisle between the two blocks (decorative, ignored by the grid)
            var aisle = NewUI("Aisle", slotGrid);
            AddImage(aisle, TrackBg, 3);
            aisle.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            aisle.anchorMin = new Vector2(0.5f, 0f);
            aisle.anchorMax = new Vector2(0.5f, 1f);
            aisle.pivot = new Vector2(0.5f, 0.5f);
            aisle.sizeDelta = new Vector2(4f, 0f);
            aisle.anchoredPosition = Vector2.zero;

            var cells = new List<KeyValuePair<string, RectTransform>>();
            for (int i = 1; i <= SlotsPerBlock; i++)
            {
                MapCell(slotGrid, "A" + i, cells);
                MapCell(slotGrid, "B" + i, cells);
            }

            var legend = NewUI("Legend", map);
            ConfigHLG(legend.gameObject.AddComponent<HorizontalLayoutGroup>(), 6, TextAnchor.MiddleLeft, false);
            Swatch(legend, Yellow);
            NewText("L_Occ", legend, "Terisi", 12, Ink, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            var gap = NewUI("Gap", legend); LE(gap, 10, 1);
            var freeSw = Swatch(legend, Hex("FFFFFF"));
            AddBorder(freeSw, FrameBorder, 3);
            NewText("L_Free", legend, "Kosong", 12, Ink, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);

            var ctrl = map.gameObject.AddComponent<MiniMapHUDController>();
            var so = new SerializedObject(ctrl);
            var arr = so.FindProperty("cells");
            arr.arraySize = cells.Count;
            for (int i = 0; i < cells.Count; i++)
            {
                var e = arr.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("slotID").stringValue = cells[i].Key;
                e.FindPropertyRelative("background").objectReferenceValue = cells[i].Value.GetComponent<Image>();
                e.FindPropertyRelative("label").objectReferenceValue = cells[i].Value.GetComponentInChildren<TMP_Text>();
            }
            so.FindProperty("summaryText").objectReferenceValue = Tmp(summary);
            so.FindProperty("emptyColor").colorValue = Hex("F8FAFC");
            so.FindProperty("emptyTextColor").colorValue = Blue;
            so.FindProperty("occupiedColor").colorValue = Yellow;
            so.FindProperty("occupiedTextColor").colorValue = Blue;
            so.ApplyModifiedProperties();

            LayoutRebuilder.ForceRebuildLayoutImmediate(map);
        }

        private static void ColumnHeader(Transform parent, string header)
        {
            var hp = NewUI("HeaderPill_" + header.Replace(" ", ""), parent);
            AddImage(hp, SoftBlue, 9);
            var hpl = hp.gameObject.AddComponent<HorizontalLayoutGroup>();
            ConfigHLG(hpl, 0, TextAnchor.MiddleCenter, true);
            hpl.padding = new RectOffset(6, 6, 3, 3);
            var le = hp.gameObject.AddComponent<LayoutElement>();
            le.minWidth = le.preferredWidth = MapCellW;
            var h = NewText("Header", hp, header, 12, Blue, FontStyles.Bold, TextAlignmentOptions.Center);
            Tmp(h).characterSpacing = 1f;
        }

        private static void MapCell(Transform grid, string id, List<KeyValuePair<string, RectTransform>> cells)
        {
            var cell = NewUI("Slot_" + id, grid);
            AddImage(cell, Hex("F8FAFC"), 8);
            var outline = cell.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0.208f, 0.678f, 0.18f);
            outline.effectDistance = new Vector2(1f, -1f);
            var lbl = NewText("Label", cell, id, 17, Blue, FontStyles.Normal, TextAlignmentOptions.Center);
            Stretch(lbl);
            Object.DestroyImmediate(lbl.GetComponent<LayoutElement>());
            cells.Add(new KeyValuePair<string, RectTransform>(id, cell));
        }

        private static RectTransform Swatch(Transform parent, Color c)
        {
            var sw = NewUI("Swatch", parent);
            AddImage(sw, c, 3);
            LE(sw, 12, 12);
            GetLE(sw).minWidth = 12;
            return sw;
        }

        /// Thin rounded ring drawn on top of the background, ignored by layout.
        private static void AddBorder(RectTransform target, Color c, float radius)
        {
            var existing = target.Find("Border");
            if (existing != null) Undo.DestroyObjectImmediate(existing.gameObject);
            var border = NewUI("Border", target);
            border.SetAsFirstSibling();
            Stretch(border);
            var img = border.gameObject.AddComponent<Image>();
            img.sprite = GetRingSprite();
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = SpriteRadius / radius;
            img.color = c;
            img.raycastTarget = false;
            border.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        }

        // ------------------------------------------------------------------ builders

        private static RectTransform Card(string name, Transform parent)
        {
            return Card(name, parent, CardBg);
        }

        private static RectTransform Card(string name, Transform parent, Color bg)
        {
            var c = NewUI(name, parent);
            AddImage(c, bg, 14);
            if (bg != Blue) AddBorder(c, CardBorder, 14);
            ConfigVLG(c.gameObject.AddComponent<VerticalLayoutGroup>(), 14, 14, 12, 14, 10);
            return c;
        }

        // Royal Blue bold label inside a soft-blue pill
        private static void SectionLabel(Transform parent, string text)
        {
            var row = NewUI("SectionRow", parent);
            ConfigHLG(row.gameObject.AddComponent<HorizontalLayoutGroup>(), 0, TextAnchor.MiddleLeft, false);
            var pill = NewUI("SectionPill", row);
            AddImage(pill, SoftBlue, 11);
            var ph = pill.gameObject.AddComponent<HorizontalLayoutGroup>();
            ConfigHLG(ph, 0, TextAnchor.MiddleCenter, false);
            ph.padding = new RectOffset(10, 10, 4, 4);
            var t = NewText("SectionLabel", pill, text, 12, Blue, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
            Tmp(t).characterSpacing = 1.5f;
        }

        private static void SectionLabel(Transform parent, string text, Color color)
        {
            var t = NewText("SectionLabel", parent, text, 12, color, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
            Tmp(t).characterSpacing = 2f;
        }

        private static RectTransform Bar(string name, Transform parent, float h, out Image fillImg)
        {
            return Bar(name, parent, h, out fillImg, TrackBg);
        }

        private static RectTransform Bar(string name, Transform parent, float h, out Image fillImg, Color trackColor)
        {
            var track = NewUI(name, parent);
            AddImage(track, trackColor, h * 0.5f);
            LE(track, -1, h);
            GetLE(track).minHeight = h;
            var fill = NewUI("Fill", track);
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(0f, 1f);
            fill.offsetMin = Vector2.zero;
            fill.offsetMax = Vector2.zero;
            fillImg = AddImage(fill, Yellow, h * 0.5f);
            return fill;
        }

        private static void StatCol(Transform parent, string name, RectTransform value, RectTransform label, string labelText, Color bg, Color valueColor, Color labelColor)
        {
            var col = NewUI(name, parent);
            AddImage(col, bg, 10);
            ConfigVLG(col.gameObject.AddComponent<VerticalLayoutGroup>(), 6, 6, 8, 8, 0);
            LE(col, 0, -1, 1);
            value.SetParent(col, false);
            StyleText(value, "0", 20, valueColor, FontStyles.Bold, TextAlignmentOptions.Center);
            label.SetParent(col, false);
            StyleText(label, labelText, 12, labelColor, FontStyles.Bold, TextAlignmentOptions.Center);
            Tmp(label).characterSpacing = 1f;
        }

        private static RectTransform BlockRow(Transform parent, string name, string title, string range, out TMP_Text count, out Image fillImg)
        {
            var row = NewUI(name, parent);
            ConfigVLG(row.gameObject.AddComponent<VerticalLayoutGroup>(), 0, 0, 0, 0, 6);
            var top = NewUI("TopRow", row);
            ConfigHLG(top.gameObject.AddComponent<HorizontalLayoutGroup>(), 6, TextAnchor.MiddleLeft, false);
            var tTitle = NewText("Title", top, "<b>" + title + "</b>  <color=#475569><size=13>" + range + "</size></color>", 16, Blue, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            LE(tTitle, -1, -1, 1);
            var tCount = NewText("Count", top, "0/" + SlotsPerBlock + " Terisi", 18, Blue, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
            count = Tmp(tCount);
            return Bar("MiniProgress", row, 8, out fillImg);
        }

        private static Image GateBadge(Transform parent, string name, RectTransform text, string label)
        {
            var badge = NewUI(name, parent);
            var img = AddImage(badge, TrackBg, 20);
            LE(badge, 0, 40, 1);
            text.SetParent(badge, false);
            StyleText(text, "<size=85%>" + label + "</size>  <b>CLOSED</b>", 14, Ink, FontStyles.Normal, TextAlignmentOptions.Center);
            Stretch(text);
            var le = text.GetComponent<LayoutElement>();
            if (le != null) Object.DestroyImmediate(le);
            return img;
        }

        private static Button PillButton(Transform parent, string name, string text, float h, Color bg, out Image img, out TMP_Text label)
        {
            var b = NewUI(name, parent);
            img = AddImage(b, bg, 8);
            img.raycastTarget = true;
            LE(b, 0, h, 1);
            var button = b.gameObject.AddComponent<Button>();
            button.targetGraphic = img;
            button.colors = HoverColors();
            var t = NewText("Label", b, text, 13, TextMain, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(t);
            Object.DestroyImmediate(t.GetComponent<LayoutElement>());
            Tmp(t).characterSpacing = 1f;
            label = Tmp(t);
            return button;
        }

        private static void SetBlock(SerializedProperty p, string prefix, TMP_Text count, RectTransform fill, Image img)
        {
            p.FindPropertyRelative("prefix").stringValue = prefix;
            p.FindPropertyRelative("countText").objectReferenceValue = count;
            p.FindPropertyRelative("fill").objectReferenceValue = fill;
            p.FindPropertyRelative("fillImage").objectReferenceValue = img;
        }

        // ------------------------------------------------------------------ primitives

        private static RectTransform NewUI(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(go, "Build sidebar");
            go.layer = 5;
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static RectTransform NewText(string name, Transform parent, string text, float size, Color c, FontStyles style, TextAlignmentOptions align)
        {
            var rt = NewUI(name, parent);
            rt.gameObject.AddComponent<TextMeshProUGUI>();
            StyleText(rt, text, size, c, style, align);
            return rt;
        }

        private static void StyleText(RectTransform rt, string text, float size, Color c, FontStyles style, TextAlignmentOptions align)
        {
            var t = Tmp(rt);
            t.text = text;
            t.enableAutoSizing = false;
            t.fontSize = size;
            t.color = c;
            t.fontStyle = style;
            t.alignment = align;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.richText = true;
            t.raycastTarget = false;
            t.margin = Vector4.zero;
            t.characterSpacing = 0f;
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;

            // Reserve enough height for the glyphs so stacked layouts never overlap.
            var le = GetLE(rt);
            ResetLE(le);
            le.minHeight = Mathf.Ceil(size * 1.3f);
        }

        private static TMP_Text Tmp(Component c) { return c.GetComponent<TMP_Text>(); }

        private static Image AddImage(RectTransform rt, Color c, float radius)
        {
            var img = rt.gameObject.AddComponent<Image>();
            StyleImage(img, c, radius);
            img.raycastTarget = false;
            return img;
        }

        private static void StyleImage(Image img, Color c, float radius)
        {
            if (img == null) return;
            img.enabled = true;
            img.color = c;
            if (radius > 0f)
            {
                img.sprite = _sprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = SpriteRadius / radius;
                img.fillCenter = true;
            }
            else
            {
                img.sprite = null;
                img.type = Image.Type.Simple;
            }
        }

        private static void ConfigVLG(VerticalLayoutGroup v, int l, int r, int t, int b, float spacing)
        {
            v.padding = new RectOffset(l, r, t, b);
            v.spacing = spacing;
            v.childAlignment = TextAnchor.UpperLeft;
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            v.childScaleWidth = false;
            v.childScaleHeight = false;
        }

        private static void ConfigHLG(HorizontalLayoutGroup h, float spacing, TextAnchor align, bool expandWidth)
        {
            h.padding = new RectOffset(0, 0, 0, 0);
            h.spacing = spacing;
            h.childAlignment = align;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = expandWidth;
            h.childForceExpandHeight = false;
        }

        private static LayoutElement GetLE(Component c) { return GetOrAdd<LayoutElement>(c.gameObject); }

        private static void LE(Component c, float prefW, float prefH, float flexW = -1)
        {
            var le = GetLE(c);
            float keepMin = le.minHeight;
            ResetLE(le);
            le.minHeight = keepMin;
            le.preferredWidth = prefW;
            le.preferredHeight = prefH;
            le.flexibleWidth = flexW;
            if (prefH > 0) le.minHeight = prefH;
        }

        private static void ResetLE(LayoutElement le)
        {
            le.ignoreLayout = false;
            le.minWidth = -1; le.minHeight = -1;
            le.preferredWidth = -1; le.preferredHeight = -1;
            le.flexibleWidth = -1; le.flexibleHeight = -1;
        }

        private static void Center(RectTransform rt, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(w, h);
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static ColorBlock HoverColors()
        {
            var cb = ColorBlock.defaultColorBlock;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(0.85f, 0.9f, 1f, 1f);
            cb.pressedColor = new Color(0.7f, 0.75f, 0.85f, 1f);
            cb.selectedColor = Color.white;
            cb.fadeDuration = 0.08f;
            return cb;
        }

        private static T GetOrAdd<T>(GameObject go) where T : Component
        {
            var c = go.GetComponent<T>();
            return c != null ? c : go.AddComponent<T>();
        }

        private static void ClearChildren(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) Undo.DestroyObjectImmediate(t.GetChild(i).gameObject);
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root)
            {
                if (c.name == "MiniMapPanel" || c.name == "LogPanel") continue;
                var f = FindDeep(c, name);
                if (f != null) return f;
            }
            return null;
        }

        private static GameObject FindRoot(string name)
        {
            foreach (var g in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
                if (g.name == name) return g;
            return null;
        }

        private static Color Hex(string hex, float a = 1f)
        {
            Color c;
            ColorUtility.TryParseHtmlString("#" + hex, out c);
            c.a = a;
            return c;
        }

        private static Sprite GetRingSprite()
        {
            var s = AssetDatabase.LoadAssetAtPath<Sprite>(RingPath);
            if (s != null) return s;
            Directory.CreateDirectory(Path.GetDirectoryName(RingPath));
            const int size = 64;
            const float stroke = 3f;
            float rad = SpriteRadius;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float cx = Mathf.Clamp(px, rad, size - rad);
                    float cy = Mathf.Clamp(py, rad, size - rad);
                    float d = Vector2.Distance(new Vector2(px, py), new Vector2(cx, cy));
                    // distance from the outer edge, inwards
                    float inside = rad - d;
                    float a = Mathf.Clamp01(inside + 0.5f) * Mathf.Clamp01(stroke - inside + 0.5f);
                    tex.SetPixel(x, y, new Color(1, 1, 1, a));
                }
            }
            File.WriteAllBytes(RingPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(RingPath, ImportAssetOptions.ForceSynchronousImport);
            var ti = (TextureImporter)AssetImporter.GetAtPath(RingPath);
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.spriteBorder = new Vector4(rad, rad, rad, rad);
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(RingPath);
        }

        private static Sprite GetRoundedSprite()
        {
            var s = AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
            if (s != null) return s;

            Directory.CreateDirectory(Path.GetDirectoryName(SpritePath));
            const int size = 64;
            float rad = SpriteRadius;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float cx = Mathf.Clamp(px, rad, size - rad);
                    float cy = Mathf.Clamp(py, rad, size - rad);
                    float d = Vector2.Distance(new Vector2(px, py), new Vector2(cx, cy));
                    float a = Mathf.Clamp01(rad - d + 0.5f);
                    tex.SetPixel(x, y, new Color(1, 1, 1, a));
                }
            }
            File.WriteAllBytes(SpritePath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(SpritePath, ImportAssetOptions.ForceSynchronousImport);

            var ti = (TextureImporter)AssetImporter.GetAtPath(SpritePath);
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.spriteBorder = new Vector4(rad, rad, rad, rad);
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.filterMode = FilterMode.Bilinear;
            ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
        }
    }
}
#endif
