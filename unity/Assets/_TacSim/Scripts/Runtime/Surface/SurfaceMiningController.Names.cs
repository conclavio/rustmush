using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using TMPro;
using UnityEngine;

namespace TacSim.Surface
{
    /// <summary>
    /// Which names over the ground are seen. They stand where the camera has them, so one of them can lie behind a card, which lets the scene shine
    /// through, or on another name. Such a name is left out. Its mark stays in the view, and the map and the list have the name too.
    /// </summary>
    public sealed partial class SurfaceMiningController
    {
        /// <summary>For tests, whose camera sees nothing: where a name stands, from the middle of the screen.</summary>
        internal Func<string, Rect> PlaceOfNameForTests;
        /// <summary>The way from a name to a card. One that came back needs more of it than one that is there, so that none blinks at the edge of a card.</summary>
        private const float Away = 4f, BackFrom = 10f;

        /// <summary>All the names in the view: first that of the step of the quest and that of the picked rig, and then the nearest.</summary>
        private IEnumerable<TextMeshPro> NamesInView(Vector3 eye)
        {
            var picked = NameOf(ActiveRoverRig?.Root);
            var readings = _labels.Where(label => label != null).Select(label => NameOf(label.gameObject)).ToList();
            var others = _otherRigsRoot == null ? Array.Empty<TextMeshPro>() : _otherRigsRoot.GetComponentsInChildren<WorldBillboard>(true).Select(board => board.NameplateText).ToArray();
            return readings.Concat(others).Append(picked).Where(name => name != null && name.gameObject.activeInHierarchy && !string.IsNullOrEmpty(name.text))
                .OrderByDescending(name => _stepTarget != null && name.text.StartsWith(_stepTarget + " ", StringComparison.Ordinal)).ThenByDescending(name => name == picked)
                .ThenBy(name => Vector3.Distance(eye, name.transform.position));
        }

        private static TextMeshPro NameOf(GameObject from) => from == null ? null : from.GetComponentInChildren<WorldBillboard>(true)?.NameplateText;

        /// <summary>In each frame of the screen of a rig.</summary>
        /// <param name="canvas">The size of the HUD.</param>
        /// <param name="covered">Where its parts and the windows are, from the middle of the screen.</param>
        internal void KeepNamesClear(Vector2 canvas, IReadOnlyList<Rect> covered)
        {
            var camera = Camera.main;
            if (camera == null && PlaceOfNameForTests == null) return;
            var taken = new List<Rect>(covered ?? Array.Empty<Rect>());
            foreach (var name in NamesInView(camera == null ? Vector3.zero : camera.transform.position))
            {
                if (PlaceOf(name) is not { } at) continue;
                float more = name.enabled ? Away : BackFrom;
                var wide = new Rect(at.x - more, at.y - more, at.width + 2f * more, at.height + 2f * more);
                name.enabled = !taken.Exists(one => one.Overlaps(wide));
                if (name.enabled) taken.Add(at);
            }

            // From the middle of the screen, as the parts of the HUD. Null behind the camera.
            Rect? PlaceOf(TextMeshPro name)
            {
                if (PlaceOfNameForTests != null) return PlaceOfNameForTests(name.text);
                var middle = On(name.transform.position);
                if (middle.z <= 0.1f) return null;
                var size = name.transform.lossyScale;
                float wide = Mathf.Max(0.01f, name.preferredWidth);
                // At the side of a wide view the outer half of a name is longer than the inner one.
                var end = camera.transform.right * (wide * size.x * 0.5f);
                float half = Mathf.Max(Mathf.Abs(On(name.transform.position + end).x - middle.x), Mathf.Abs(On(name.transform.position - end).x - middle.x));
                // It is one line. In the world ten of its size are one meter.
                float high = half * name.fontSize * 0.12f / wide;
                return new Rect(middle.x - half, middle.y - high, 2f * half, 2f * high);
            }

            Vector3 On(Vector3 place)
            {
                var at = camera.WorldToScreenPoint(place);
                return new Vector3((at.x / Screen.width - 0.5f) * canvas.x, (at.y / Screen.height - 0.5f) * canvas.y, at.z);
            }
        }

        /// <summary>The screen of the rig is gone, and nothing covers the ground any more.</summary>
        internal void ShowAllNames()
        {
            foreach (var name in NamesInView(Vector3.zero)) name.enabled = true;
        }
    }
}
