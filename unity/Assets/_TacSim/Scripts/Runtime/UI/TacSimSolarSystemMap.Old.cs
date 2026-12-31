using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// What the old panes of the chart share while they stand in the new window: how one is a view, and the makers of their boxes and buttons.
    /// It goes with the last of them.
    /// </summary>
    public sealed partial class TacSimSolarSystemMap
    {
        private sealed class OldPane : ITacSimChartView
        {
            internal GameObject Root;
            internal Action<TacSimChartState> Draws;
            internal Func<string> Says;
            internal Action Hides;

            public void Draw(TacSimChartState state, Vector2 size) => Draws(state);

            public void SetShown(bool on)
            {
                if (Root.activeSelf != on) Root.SetActive(on);
                if (!on) Hides?.Invoke();
            }

            public void Reset() { }
            public bool Leaves() => false;
            public string Words => Says?.Invoke() ?? string.Empty;
        }

        private static readonly Color OldBack = new Color(0.02f, 0.04f, 0.07f, 0.96f);

        /// <summary>A list that scrolls, between two heights of its pane.</summary>
        private Transform MakeOldList(Transform pane, string name, float from, float to)
        {
            var view = CreatePanel(pane, $"{name}Viewport", new Vector2(0f, from), new Vector2(1f, to), new Vector2(10f, 4f), new Vector2(-10f, -4f), new Color(0.02f, 0.04f, 0.07f, 0.92f));
            view.AddComponent<RectMask2D>();
            var scroll = TacSimScroll.AddTo(view);
            var contentGo = new GameObject($"{name}Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(view.transform, false);
            var content = contentGo.GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;
            var rows = contentGo.GetComponent<VerticalLayoutGroup>();
            rows.spacing = 4f;
            rows.padding = new RectOffset(6, 6, 6, 6);
            rows.childControlWidth = true;
            // The height of a row is in its layout element, which the group reads only when it controls the height.
            rows.childControlHeight = true;
            rows.childForceExpandWidth = true;
            rows.childForceExpandHeight = false;
            contentGo.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = view.GetComponent<RectTransform>();
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 26f;
            return contentGo.transform;
        }

        private Text MakeOldText(Transform pane, float from, float to)
        {
            var box = CreatePanel(pane, "TargetDossierBox", new Vector2(0f, from), new Vector2(1f, to), new Vector2(10f, 4f), new Vector2(-10f, -4f), new Color(0.04f, 0.08f, 0.13f, 0.95f));
            var text = CreateText(box.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.94f, 0.98f));
            TacSimEconomyPanels.MakeScrolling(box, text);
            return text;
        }

        private GameObject MakeOldRow(Transform pane, string name, float from, float to)
        {
            var row = CreatePanel(pane, name, new Vector2(0f, from), new Vector2(1f, to), new Vector2(10f, 2f), new Vector2(-10f, -2f), Color.clear);
            var buttons = row.AddComponent<HorizontalLayoutGroup>();
            buttons.spacing = 6f;
            buttons.childControlWidth = true;
            buttons.childControlHeight = true;
            buttons.childForceExpandWidth = true;
            return row;
        }

        private static void EmptyOldList(Transform list)
        {
            for (int i = list.childCount - 1; i >= 0; i--)
            {
                var row = list.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(row);
                else DestroyImmediate(row);
            }
        }

        private void AddOldRow(Transform list, string label, Color color, float height, Action press)
        {
            var element = CreateButton(list, label, color, press).gameObject.AddComponent<LayoutElement>();
            element.minHeight = element.preferredHeight = height;
        }

        /// <summary>What a button or a text reads on this side, after all news was drawn.</summary>
        private string OldWords(TacSimChartTab side, Text text)
        {
            Read(side);
            return text != null ? text.text : string.Empty;
        }

        private bool IsOldShown(TacSimChartTab side, Button button)
        {
            Read(side);
            return button != null && button.gameObject.activeSelf;
        }

        private bool IsOldOn(TacSimChartTab side, Button button) => IsOldShown(side, button) && button.interactable;

        private GameObject CreatePanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), anchorMin, anchorMax, offsetMin, offsetMax);
            var img = go.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg);
            return go;
        }

        private Text CreateText(Transform parent, string content, int size, FontStyle style, TextAnchor align, Color color)
        {
            var t = TacSimFonts.CreateText(parent, "Text", _font, content, size, style, align, color);
            t.supportRichText = false;
            t.raycastTarget = false;
            return t;
        }

        private Button CreateButton(Transform parent, string label, Color bg, Action onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: true);
            btn.onClick.AddListener(() => onClick?.Invoke());

            var txt = CreateText(go.transform, label, 12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = 9;
            txt.resizeTextMaxSize = 12;
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 2f), new Vector2(-6f, -2f));
            return btn;
        }

        private static void SetRect(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
        }
    }
}
