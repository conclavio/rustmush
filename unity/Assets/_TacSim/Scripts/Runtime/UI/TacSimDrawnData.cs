using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// A digest of the data that a desk draws. A desk that keeps the digest of its last drawing can leave its
    /// cards alone when a line arrives that changes nothing on them (53a B-107).
    /// </summary>
    public static class TacSimDrawnData
    {
        private const int MaxDepth = 12;
        private static readonly Dictionary<Type, FieldInfo[]> FieldsOf = new Dictionary<Type, FieldInfo[]>();

        /// <summary>
        /// Two calls give the same number when every value in the parts is the same: text, numbers, lists and
        /// the fields of each object. Unity objects and event handlers are left out.
        /// </summary>
        public static ulong Digest(params object[] parts)
        {
            ulong hash = 14695981039346656037UL;
            foreach (object part in parts) Add(ref hash, part, 0);
            return hash;
        }

        private static void Add(ref ulong hash, object value, int depth)
        {
            if (value == null)
            {
                AddText(ref hash, "null");
                return;
            }
            if (value is UnityEngine.Object || value is Delegate || depth > MaxDepth) return;
            Type type = value.GetType();
            if (value is string || type.IsPrimitive || type.IsEnum || value is decimal)
            {
                AddText(ref hash, Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            AddText(ref hash, type.Name);
            if (value is IEnumerable items)
            {
                foreach (object item in items) Add(ref hash, item, depth + 1);
                AddText(ref hash, "end");
                return;
            }
            foreach (FieldInfo field in FieldsFor(type)) Add(ref hash, field.GetValue(value), depth + 1);
        }

        private static FieldInfo[] FieldsFor(Type type)
        {
            if (!FieldsOf.TryGetValue(type, out FieldInfo[] fields))
            {
                // The moment a feed came in is not drawn, and it differs in two equal feeds. So does the clock of the game, which each
                // frame sets, and what holds the feeds: a desk draws what was read from them.
                fields = Array.FindAll(
                    type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic),
                    field => !field.Name.Contains("CapturedAt") && !HoldsFeeds(field.FieldType));
                FieldsOf[type] = fields;
            }
            return fields;
        }

        private static bool HoldsFeeds(Type type) =>
            type == typeof(PortFeedStore) || type == typeof(PortFeedPane) || type == typeof(PortSectionView) || type == typeof(JsonNode) ||
            type == typeof(TacSimSentTrades) || type == typeof(TacSimBatchCommandQueue) || type == typeof(TacSim.World.TacSimPassages) || type == typeof(TacSim.World.TacSimGameClock) || Array.Exists(type.GetGenericArguments(), HoldsFeeds);

        private static void AddText(ref ulong hash, string text)
        {
            unchecked
            {
                foreach (char c in text) hash = (hash ^ c) * 1099511628211UL;
                hash = (hash ^ 0xFFFFUL) * 1099511628211UL;
            }
        }
    }
}
