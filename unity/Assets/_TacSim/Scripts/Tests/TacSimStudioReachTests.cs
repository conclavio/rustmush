// Every public method of the content studio is reached from the running client (doc 53, CS.10b). A method that
// only tests call is a control that nobody has, or code that nobody needs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimStudioReachTests
    {
        /// <summary>The files of the studio: its window, its views, its wizards and its models.</summary>
        private static readonly Regex StudioFile = new Regex(
            @"^TacSim(ContentStudio|ContentWizard|ContentPr|Studio|Component|Corridor|QuestNpc|QuestIntegrity|Station|Look|Unit(Designer|Design|Compare|Hardpoint|Release|Vulnerability)|Arena(Studio|RouteAudit)|Encounter|Mind(Envelope|Script)|OuterBodies|Pack|PrReadiness|ReleaseDossier|SemanticDiff|StagedCatalog|SpriteSheet|Storefront|SupplyChain|GlobalSearch|BatchRebalance|CombatDuel|FleetBalance|GunCatalog|HardwareRelay|NpcDialogue|RelayConduct|WeaponCompare|SpaceMount|BallisticsPower|SensorEw|WorkspaceQuality|\w*Audit)\w*(\.\w+)?\.cs$");

        private static readonly string[] UnityMessages = { "Awake", "Start", "Update", "LateUpdate", "FixedUpdate", "OnGUI", "OnEnable", "OnDisable", "OnDestroy", "OnApplicationQuit", "OnApplicationFocus", "OnApplicationPause" };
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (OpCode)f.GetValue(null)).ToDictionary(c => c.Value);

        private static Type Outermost(Type t)
        {
            while (t.DeclaringType != null) t = t.DeclaringType;
            return t;
        }

        private static IEnumerable<MethodBase> MethodsOf(Type t) => t.GetMethods(All).Cast<MethodBase>().Concat(t.GetConstructors(All));

        /// <summary>The methods that the code of a method names, and the static constructors behind the fields that it names.</summary>
        private static IEnumerable<MethodBase> Named(MethodBase method)
        {
            var machine = method.GetCustomAttribute<StateMachineAttribute>();
            if (machine != null) foreach (var step in MethodsOf(machine.StateMachineType)) yield return step;
            if (method.DeclaringType.TypeInitializer != null) yield return method.DeclaringType.TypeInitializer;
            byte[] il = method.GetMethodBody()?.GetILAsByteArray();
            if (il == null) yield break;
            var typeArgs = method.DeclaringType.IsGenericType ? method.DeclaringType.GetGenericArguments() : null;
            var methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;
            for (int i = 0; i < il.Length;)
            {
                short value = il[i++];
                if (value == 0xFE) value = unchecked((short)(0xFE00 | il[i++]));
                var code = Codes[value];
                if (code.OperandType == OperandType.InlineMethod)
                    yield return method.Module.ResolveMethod(BitConverter.ToInt32(il, i), typeArgs, methodArgs);
                else if (code.OperandType == OperandType.InlineField)
                {
                    var init = method.Module.ResolveField(BitConverter.ToInt32(il, i), typeArgs, methodArgs).DeclaringType.TypeInitializer;
                    if (init != null) yield return init;
                }
                switch (code.OperandType)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: i += 1; break;
                    case OperandType.InlineVar: i += 2; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: i += 8; break;
                    case OperandType.InlineSwitch: i += 4 + 4 * BitConverter.ToInt32(il, i); break;
                    default: i += 4; break;
                }
            }
        }

        [Test]
        public void EveryPublicMethodOfTheStudio_IsReachedFromTheClient()
        {
            string ui = Path.GetDirectoryName(TacSimDeadControlTests.RepoPath("Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs"));
            var names = new HashSet<string>(Directory.GetFiles(ui, "*.cs").Where(p => StudioFile.IsMatch(Path.GetFileName(p)))
                .SelectMany(p => Regex.Matches(File.ReadAllText(p), @"\b(?:class|struct)\s+(\w+)").Cast<Match>().Select(m => m.Groups[1].Value)));
            Assert.That(names, Does.Contain("TacSimContentStudioModal").And.Contain("TacSimPackClonerModel").And.Contain("TacSimSpriteSheetModel"));

            var types = typeof(TacSimContentStudioModal).Assembly.GetTypes();
            bool OfStudio(Type t) => names.Contains(Outermost(t).Name);

            var reached = new HashSet<int>();
            var open = new Queue<MethodBase>();
            var module = typeof(TacSimContentStudioModal).Module;
            void Reach(MethodBase m)
            {
                if (m.Module == module && reached.Add(m.MetadataToken)) open.Enqueue(module.ResolveMethod(m.MetadataToken));
            }
            foreach (var type in types)
                foreach (var m in MethodsOf(type))
                    // Unity itself makes the components, sends them their messages, and runs what has this attribute.
                    if (!OfStudio(type) || UnityMessages.Contains(m.Name) || (m.IsConstructor && typeof(MonoBehaviour).IsAssignableFrom(type)) || m.GetCustomAttribute<RuntimeInitializeOnLoadMethodAttribute>() != null) Reach(m);
            while (open.Count > 0)
                foreach (var m in Named(open.Dequeue())) Reach(m);

            var dead = types.Where(OfStudio).SelectMany(t => t.GetMethods(All))
                .Where(m => m.IsPublic && !m.IsSpecialName && !m.IsVirtual && !reached.Contains(m.MetadataToken))
                .Select(m => $"{m.DeclaringType.Name}.{m.Name}").OrderBy(n => n, StringComparer.Ordinal).ToList();
            Assert.That(dead, Is.Empty, "Give each a control in the window, or delete it.");
        }
    }
}
