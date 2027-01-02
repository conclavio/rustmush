// Stubs for the `UnityEngine.UI` assembly (the uGUI package): the UI and EventSystems namespaces.
using System;
using System.Collections;
using System.Collections.Generic;

namespace UnityEngine
{
    namespace EventSystems
    {
        public class UIBehaviour : MonoBehaviour { }
        public class EventSystem : UIBehaviour
        {
            public static EventSystem current { get; set; }
            public bool sendNavigationEvents { get; set; } = true;
            public GameObject currentSelectedGameObject { get; set; }
            public bool IsPointerOverGameObject() => false;
            public void SetSelectedGameObject(GameObject selected) => currentSelectedGameObject = selected;
        }
        public class BaseInputModule : UIBehaviour { }
        public class StandaloneInputModule : BaseInputModule { }
        public class BaseEventData
        {
            public BaseEventData(EventSystem eventSystem) { }
            public bool used { get; private set; }
            public void Use() => used = true;
        }
        public class PointerEventData
        {
            public enum InputButton { Left, Right, Middle }
            public InputButton button { get; set; }
            public Camera enterEventCamera { get; set; }
            public Vector2 position { get; set; }
            public Vector2 delta { get; set; }
            public Vector2 scrollDelta { get; set; }
            public Camera pressEventCamera { get; set; }
        }
        public interface IPointerClickHandler { void OnPointerClick(PointerEventData eventData); }
        public interface IPointerDownHandler { void OnPointerDown(PointerEventData eventData); }
        public interface IPointerUpHandler { void OnPointerUp(PointerEventData eventData); }
        public interface IPointerEnterHandler { void OnPointerEnter(PointerEventData eventData); }
        public interface IPointerExitHandler { void OnPointerExit(PointerEventData eventData); }
        public interface IDragHandler { void OnDrag(PointerEventData eventData); }
        public interface IScrollHandler { void OnScroll(PointerEventData eventData); }
    }

    public struct UIVertex
    {
        public Vector3 position;
        public Color32 color;
        public Vector4 uv0;
    }

    /// <summary>A character of a text that was laid out. A mark of the markup has no width.</summary>
    public struct UICharInfo
    {
        public Vector2 cursorPos;
        public float charWidth;
    }

    public struct UILineInfo
    {
        public int startCharIdx;
        public int height;
        public float topY;
        public float leading;
    }

    namespace UI
    {
        public struct TextGenerationSettings
        {
            public Vector2 generationExtents;
            public int fontSize;
            public bool resizeTextForBestFit;
        }

        /// <summary>Has no letters, so it can measure none.</summary>
        public class TextGenerator
        {
            public float GetPreferredWidth(string str, TextGenerationSettings settings) => 0f;
            public float GetPreferredHeight(string str, TextGenerationSettings settings) => 0f;
            public bool PopulateWithErrors(string str, TextGenerationSettings settings, GameObject context) => true;
            public IList<UIVertex> verts { get; } = new List<UIVertex>();
            public IList<UICharInfo> characters { get; } = new List<UICharInfo>();
            public IList<UILineInfo> lines { get; } = new List<UILineInfo>();
            public int fontSizeUsedForBestFit => 0;
        }

        public sealed class UnityEvent
        {
            private Action _listeners;
            public void AddListener(Action call) => _listeners += call;
            public void RemoveAllListeners() => _listeners = null;
            public void Invoke() => _listeners?.Invoke();
        }

        public sealed class UnityEvent<T>
        {
            private Action<T> _listeners;
            public void AddListener(Action<T> call) => _listeners += call;
            public void RemoveAllListeners() => _listeners = null;
            public void Invoke(T arg) => _listeners?.Invoke(arg);
        }

        public class Graphic : EventSystems.UIBehaviour
        {
            public Color color { get; set; } = Color.white;
            public bool raycastTarget { get; set; } = true;
            public RectTransform rectTransform => transform as RectTransform ?? gameObject?.AddComponent<RectTransform>();
            /// <summary>In the engine every graphic has one from the start.</summary>
            public CanvasRenderer canvasRenderer => gameObject.GetComponent<CanvasRenderer>() ?? gameObject.AddComponent<CanvasRenderer>();
            /// <summary>The nearest one above.</summary>
            public Canvas canvas
            {
                get
                {
                    for (var at = transform; at != null; at = at.parent)
                        if (at.GetComponent<Canvas>() is { } found) return found;
                    return null;
                }
            }
            /// <summary>Nothing is drawn here. A test asks a <see cref="BaseMeshEffect"/> for its mesh itself.</summary>
            public virtual void SetVerticesDirty() { }
            public virtual void SetLayoutDirty() { }
            public Vector2 PixelAdjustPoint(Vector2 point) => point;
            public Rect GetPixelAdjustedRect() => rectTransform.rect;
            protected virtual void OnPopulateMesh(VertexHelper vh) => vh.Clear();
        }

        public class VertexHelper
        {
            private readonly List<UIVertex> _vertices = new List<UIVertex>();
            private readonly List<int> _indices = new List<int>();
            public int currentVertCount => _vertices.Count;
            public int currentIndexCount => _indices.Count;
            public void Clear() { _vertices.Clear(); _indices.Clear(); }
            public void AddVert(Vector3 position, Color32 color, Vector4 uv0) => _vertices.Add(new UIVertex { position = position, color = color, uv0 = uv0 });
            public void AddUIVertexQuad(UIVertex[] verts)
            {
                int at = _vertices.Count;
                _vertices.AddRange(verts);
                AddTriangle(at, at + 1, at + 2);
                AddTriangle(at + 2, at + 3, at);
            }
            public void AddTriangle(int idx0, int idx1, int idx2) { _indices.Add(idx0); _indices.Add(idx1); _indices.Add(idx2); }
            public void PopulateUIVertex(ref UIVertex vertex, int i) => vertex = _vertices[i];
        }

        public interface IMeshModifier { void ModifyMesh(VertexHelper verts); }

        public abstract class BaseMeshEffect : EventSystems.UIBehaviour, IMeshModifier
        {
            protected Graphic graphic => GetComponent<Graphic>();
            public abstract void ModifyMesh(VertexHelper vh);
        }

        public class MaskableGraphic : Graphic { }

        public class Image : MaskableGraphic
        {
            public enum Type { Simple, Sliced, Tiled, Filled }
            public enum FillMethod { Horizontal, Vertical, Radial90, Radial180, Radial360 }
            public Sprite sprite { get; set; }
            public Type type { get; set; }
            public FillMethod fillMethod { get; set; }
            public float fillAmount { get; set; } = 1f;
            public float pixelsPerUnitMultiplier { get; set; } = 1f;
        }

        public class RawImage : MaskableGraphic { public Texture texture { get; set; } }

        public class Text : MaskableGraphic
        {
            private string _text = string.Empty;
            /// <summary>One whose object was destroyed takes no words, as in the engine.</summary>
            public virtual string text
            {
                get => _text;
                set => _text = IsGone ? throw new MissingReferenceException("The object of type 'UnityEngine.UI.Text' has been destroyed but you are still trying to access it.") : value;
            }
            public Font font { get; set; }
            public int fontSize { get; set; } = 14;
            public FontStyle fontStyle { get; set; }
            public TextAnchor alignment { get; set; }
            public bool supportRichText { get; set; } = true;
            public HorizontalWrapMode horizontalOverflow { get; set; }
            public VerticalWrapMode verticalOverflow { get; set; }
            public bool resizeTextForBestFit { get; set; }
            public int resizeTextMinSize { get; set; } = 10;
            public int resizeTextMaxSize { get; set; } = 40;
            public float lineSpacing { get; set; } = 1f;
            public float pixelsPerUnit => 1f;
            public virtual float preferredWidth => 8f * text.Length;
            public virtual float preferredHeight => 0f;
            [NonSerialized] protected bool m_DisableFontTextureRebuiltCallback;
            public static Vector2 GetTextAnchorPivot(TextAnchor anchor) => new Vector2((int)anchor % 3 * 0.5f, 1f - (int)anchor / 3 * 0.5f);
            public TextGenerator cachedTextGenerator { get; } = new TextGenerator();
            public TextGenerator cachedTextGeneratorForLayout { get; } = new TextGenerator();
            public TextGenerationSettings GetGenerationSettings(Vector2 extents) => new TextGenerationSettings { generationExtents = extents, fontSize = fontSize };
        }

        public struct ColorBlock
        {
            public Color normalColor { get; set; }
            public Color highlightedColor { get; set; }
            public Color pressedColor { get; set; }
            public Color selectedColor { get; set; }
            public Color disabledColor { get; set; }
            public float colorMultiplier { get; set; }
            public float fadeDuration { get; set; }
            public static ColorBlock defaultColorBlock => new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = Color.white,
                pressedColor = Color.gray,
                selectedColor = Color.white,
                disabledColor = Color.gray,
                colorMultiplier = 1f,
                fadeDuration = 0.1f
            };
        }

        public class Selectable : EventSystems.UIBehaviour
        {
            public bool interactable { get; set; } = true;
            public virtual bool IsInteractable() => interactable;
            public Graphic targetGraphic { get; set; }
            public Image image { get; set; }
            public ColorBlock colors { get; set; } = ColorBlock.defaultColorBlock;
            public virtual void Select() { }
        }

        public class Button : Selectable
        {
            public UnityEvent onClick { get; } = new UnityEvent();
        }

        public class InputField : Selectable
        {
            public enum ContentType { Standard, Autocorrected, IntegerNumber, DecimalNumber, Alphanumeric, Name, EmailAddress, Password, Pin, Custom }
            public enum LineType { SingleLine, MultiLineSubmit, MultiLineNewline }
            private string _text = string.Empty;
            private bool _isFocused;
            protected override void OnGone() => _text = string.Empty;
            public string text
            {
                get => _text;
                set => SetText(value, sendCallback: true);
            }
            public Text textComponent { get; set; }
            public Graphic placeholder { get; set; }
            public ContentType contentType { get; set; }
            public LineType lineType { get; set; }
            public int characterLimit { get; set; }
            public bool readOnly { get; set; }
            public float caretBlinkRate { get; set; } = 0.85f;
            public Color caretColor { get; set; }
            public Color selectionColor { get; set; }
            public bool customCaretColor { get; set; }
            public int caretPosition { get; set; }
            public int selectionAnchorPosition { get; set; }
            public int selectionFocusPosition { get; set; }
            public bool isFocused => _isFocused;
            /// <summary>Esc ended the last typing. The engine then puts the text back that stood there before.</summary>
            public bool wasCanceled { get; private set; }
            public UnityEvent<string> onValueChanged { get; } = new UnityEvent<string>();
            public UnityEvent<string> onEndEdit { get; } = new UnityEvent<string>();
            public UnityEvent<string> onSubmit { get; } = new UnityEvent<string>();
            public void SetTextWithoutNotify(string input) => SetText(input, sendCallback: false);
            public void ActivateInputField()
            {
                if (_isFocused) return;
                _isFocused = _selects = true;
                _textBefore = _text;
                wasCanceled = false;
            }
            /// <summary>Shows the text in the box. A single key does not: only a new text and the end of the keys of a frame do.</summary>
            public void ForceLabelUpdate()
            {
                if (textComponent != null) textComponent.text = _text;
            }
            /// <summary>After Esc the old text comes back, as if it was typed. Each way out ends the edit.</summary>
            public void DeactivateInputField()
            {
                if (!_isFocused) return;
                _isFocused = _selects = false;
                if (wasCanceled) text = _textBefore;
                onEndEdit.Invoke(_text);
            }
            private string _textBefore = string.Empty;
            private bool _selects;
            /// <summary>The selected field gets the keys of a frame here, before any `Update`.</summary>
            public virtual void OnUpdateSelected(EventSystems.BaseEventData eventData)
            {
                if (!_isFocused) return;
                var key = new Event();
                while (Event.PopEvent(key))
                {
                    if (key.rawType != EventType.KeyDown) continue;
                    ProcessEvent(key);
                    bool submits = key.keyCode == KeyCode.Return && lineType != LineType.MultiLineNewline;
                    if (submits && !wasCanceled) onSubmit.Invoke(_text);
                    if (submits || key.keyCode == KeyCode.Escape) DeactivateInputField();
                }
                ForceLabelUpdate();
                eventData.Use();
            }
            /// <summary>One key. Esc only notes that the typing was canceled.</summary>
            public void ProcessEvent(Event e)
            {
                if (e.keyCode == KeyCode.Escape) wasCanceled = true;
                else if (e.keyCode != KeyCode.Return && e.character != 0) Append(e.character);
                else if (e.keyCode == KeyCode.Return && lineType == LineType.MultiLineNewline) Append('\n');
            }
            /// <summary>What is pasted goes in letter by letter.</summary>
            protected virtual void Append(string input)
            {
                foreach (char one in input)
                    if (one >= ' ' || one == '\t' || one == '\r' || one == '\n') Append(one);
            }
            protected virtual void Append(char input)
            {
                if (characterLimit > 0 && _text.Length >= characterLimit) return;
                onValueChanged.Invoke(_text += input);
            }
            /// <summary>The engine gives the keys to the field at the end of the frame, and selects all that stands in it.</summary>
            protected virtual void LateUpdate()
            {
                if (!_selects) return;
                _selects = false;
                selectionAnchorPosition = _text.Length;
                caretPosition = selectionFocusPosition = 0;
            }
            public void MoveTextEnd(bool shift)
            {
                int len = _text.Length;
                caretPosition = len;
                selectionFocusPosition = len;
                if (!shift) selectionAnchorPosition = len;
            }
            public override void Select() => ActivateInputField();

            private void SetText(string value, bool sendCallback)
            {
                // Real Unity uGUI InputField normalizes null to empty, strips embedded NULs,
                // and invokes onValueChanged whenever the normalized text changes.
                string normalized = (value ?? string.Empty).Replace("\0", string.Empty);
                if (characterLimit > 0 && normalized.Length > characterLimit) normalized = normalized.Substring(0, characterLimit);
                if (_text == normalized)
                    return;
                _text = normalized;
                if (sendCallback)
                    onValueChanged.Invoke(_text);
                ForceLabelUpdate();
            }
        }

        public class Scrollbar : Selectable
        {
            public enum Direction { LeftToRight, RightToLeft, BottomToTop, TopToBottom }
            public RectTransform handleRect { get; set; }
            public Direction direction { get; set; }
            /// <summary>The pane that this bar moves.</summary>
            internal ScrollRect Moves;
            private float _value;
            public float value
            {
                get => _value;
                set
                {
                    // A bar moves its pane at once, and Unity throws while the pane has no content.
                    if (value != _value && Moves != null && Moves.content == null)
                        throw new System.NullReferenceException("a bar moved a ScrollRect that has no content yet");
                    _value = value;
                }
            }
            public float size { get; set; } = 0.2f;
            public int numberOfSteps { get; set; }
        }

        public class Slider : Selectable
        {
            public enum Direction { LeftToRight, RightToLeft, BottomToTop, TopToBottom }
            public RectTransform fillRect { get; set; }
            public RectTransform handleRect { get; set; }
            public Direction direction { get; set; }
            public float minValue { get; set; }
            public float maxValue { get; set; } = 1f;
            public bool wholeNumbers { get; set; }
            private float _value;
            public float value
            {
                get => _value;
                set
                {
                    float next = wholeNumbers ? Mathf.Round(Mathf.Clamp(value, minValue, maxValue)) : Mathf.Clamp(value, minValue, maxValue);
                    if (Mathf.Abs(_value - next) > 0.0001f)
                    {
                        _value = next;
                        onValueChanged.Invoke(_value);
                    }
                }
            }
            public UnityEvent<float> onValueChanged { get; set; } = new UnityEvent<float>();
        }

        public class ScrollRect : EventSystems.UIBehaviour
        {
            public enum MovementType { Unrestricted, Elastic, Clamped }
            public enum ScrollbarVisibility { Permanent, AutoHide, AutoHideAndExpandViewport }
            public RectTransform content { get; set; }
            public RectTransform viewport { get; set; }
            public bool horizontal { get; set; }
            public bool vertical { get; set; } = true;
            public MovementType movementType { get; set; }
            public float scrollSensitivity { get; set; } = 1f;
            public Vector2 normalizedPosition { get; set; }
            public float verticalNormalizedPosition { get; set; }
            private Scrollbar _verticalScrollbar;
            public Scrollbar verticalScrollbar
            {
                get => _verticalScrollbar;
                set
                {
                    _verticalScrollbar = value;
                    if (value != null) value.Moves = this;
                }
            }
            public ScrollbarVisibility verticalScrollbarVisibility { get; set; }
            public float verticalScrollbarSpacing { get; set; }
            public UnityEvent<Vector2> onValueChanged { get; } = new UnityEvent<Vector2>();
        }

        public class Mask : EventSystems.UIBehaviour { public bool showMaskGraphic { get; set; } }
        public class RectMask2D : EventSystems.UIBehaviour { }

        public class CanvasScaler : EventSystems.UIBehaviour
        {
            public enum ScaleMode { ConstantPixelSize, ScaleWithScreenSize, ConstantPhysicalSize }
            public enum ScreenMatchMode { MatchWidthOrHeight, Expand, Shrink }
            public ScaleMode uiScaleMode { get; set; }
            public Vector2 referenceResolution { get; set; }
            public ScreenMatchMode screenMatchMode { get; set; }
            public float matchWidthOrHeight { get; set; }
            public float scaleFactor { get; set; } = 1f;
        }

        public class GraphicRaycaster : EventSystems.UIBehaviour { }

        public struct RectOffset
        {
            public int left, right, top, bottom;
            public RectOffset(int l, int r, int t, int b) { left = l; right = r; top = t; bottom = b; }
        }

        public abstract class LayoutGroup : EventSystems.UIBehaviour
        {
            public RectOffset padding { get; set; }
            public TextAnchor childAlignment { get; set; }
        }

        public abstract class HorizontalOrVerticalLayoutGroup : LayoutGroup
        {
            public float spacing { get; set; }
            public bool childForceExpandWidth { get; set; }
            public bool childForceExpandHeight { get; set; }
            public bool childControlWidth { get; set; }
            public bool childControlHeight { get; set; }
        }

        public class VerticalLayoutGroup : HorizontalOrVerticalLayoutGroup { }
        public class HorizontalLayoutGroup : HorizontalOrVerticalLayoutGroup { }
        public class GridLayoutGroup : LayoutGroup
        {
            public Vector2 cellSize { get; set; }
            public Vector2 spacing { get; set; }
        }

        public class ContentSizeFitter : EventSystems.UIBehaviour
        {
            public enum FitMode { Unconstrained, MinSize, PreferredSize }
            public FitMode horizontalFit { get; set; }
            public FitMode verticalFit { get; set; }
        }

        public class AspectRatioFitter : EventSystems.UIBehaviour
        {
            public enum AspectMode { None, WidthControlsHeight, HeightControlsWidth, FitInParent, EnvelopeParent }
            public AspectMode aspectMode { get; set; }
            public float aspectRatio { get; set; } = 1f;
        }

        public class LayoutElement : EventSystems.UIBehaviour
        {
            public float minWidth { get; set; }
            public float minHeight { get; set; }
            public float preferredWidth { get; set; }
            public float preferredHeight { get; set; }
            public float flexibleWidth { get; set; }
            public float flexibleHeight { get; set; }
        }

        public static class LayoutRebuilder
        {
            public static void ForceRebuildLayoutImmediate(RectTransform layoutRoot) { }
        }

        public class Shadow : EventSystems.UIBehaviour
        {
            public Color effectColor { get; set; }
            public Vector2 effectDistance { get; set; }
        }
        public class Outline : Shadow { }
    }
}
