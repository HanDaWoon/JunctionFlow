using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Game.Simulation;
using HarmonyLib;
using Unity.Burst.Intrinsics;
using Unity.Entities;
using Unity.Jobs;
using UnityEngine;

namespace JunctionFlow
{
    internal struct Recheck : IComponentData { }

    internal static class Schedule
    {
        [ThreadStatic] internal static bool Active;
        [ThreadStatic] internal static BypassLookup Overrides;

        private const string CivicId = "local.cities2.civicservicetraffic";
        private const string CivicType = "CivicServiceTraffic.EmergencyNavigation";
        private static readonly Type NativeJob = AccessTools.Inner(typeof(CarNavigationSystem), "UpdateNavigationJob");
        private static readonly ConditionalWeakTable<CarNavigationSystem, Groups> Cache =
            new ConditionalWeakTable<CarNavigationSystem, Groups>();
        private delegate EntityQuery CreateQuery(CarNavigationSystem system, EntityQueryDesc[] descriptions);
        private static CreateQuery getQuery;
        private static Harmony owner;
        private static MethodInfo civic, attempted;
        private static bool warned;

        internal static void Install(Harmony harmony)
        {
            owner = harmony;
            civic = attempted = null;
            warned = false;
            getQuery = (CreateQuery)Delegate.CreateDelegate(typeof(CreateQuery),
                AccessTools.Method(typeof(ComponentSystemBase), "GetEntityQuery", new[] { typeof(EntityQueryDesc[]) }));
            var wrapper = typeof(SelectedJob<>).MakeGenericType(NativeJob);
            AccessTools.Method(typeof(JobChunkExtensions), "EarlyJobInit").MakeGenericMethod(wrapper).Invoke(null, null);
            harmony.Patch(AccessTools.Method(typeof(CarNavigationSystem), "OnCreate"),
                postfix: new HarmonyMethod(typeof(Schedule), nameof(Prepare)));
            harmony.Patch(AccessTools.Method(typeof(CarNavigationSystem), "OnUpdate"),
                prefix: new HarmonyMethod(typeof(Schedule), nameof(Prepare)),
                transpiler: new HarmonyMethod(typeof(Schedule), nameof(Route)) { after = new[] { CivicId } });
        }

        private static void Warn(string reason)
        {
            if (warned) return;
            warned = true;
            Debug.LogWarning("[JunctionFlow] Keeping the original navigation schedule. " + reason);
        }

        // A running world can predate either mod. Read the actual incoming query at the
        // scheduling site instead of replacing m_VehicleQuery or CST's cached queries.
        private static void Prepare(CarNavigationSystem __instance)
        {
            if (civic != null && civic != attempted)
            {
                attempted = civic;
                try
                {
                    owner.Patch(civic, transpiler: new HarmonyMethod(typeof(Schedule), nameof(RouteOrdinary)));
                }
                catch (Exception e) { Warn(e.Message); }
            }
            if (Cache.TryGetValue(__instance, out _)) return;
            var groups = new Groups();
            Cache.Add(__instance, groups);
            try
            {
                // Register the read dependency before OnUpdate acquires its input handle.
                _ = __instance.GetComponentLookup<Recheck>(true);
                _ = new BypassLookup(__instance);
                groups.Simulation = __instance.World.GetExistingSystemManaged<SimulationSystem>();
            }
            catch (Exception e) { Warn(e.Message); }
        }

        private static bool NativeCall(CodeInstruction i) =>
            i.opcode == OpCodes.Call && i.operand is MethodInfo method &&
            method.DeclaringType == typeof(JobChunkExtensions) &&
            method.Name == nameof(JobChunkExtensions.ScheduleParallel) &&
            method.IsGenericMethod && method.GetGenericArguments()[0] == NativeJob &&
            method.GetParameters().Length == 3;

        private static IEnumerable<CodeInstruction> Route(IEnumerable<CodeInstruction> source)
        {
            var code = source.ToList();
            var calls = code.Where(i => i.opcode == OpCodes.Call && i.operand is MethodInfo m &&
                m.DeclaringType?.FullName == CivicType && m.Name == "Schedule" &&
                m.IsGenericMethod && m.GetGenericArguments()[0] == NativeJob).ToArray();
            int count = code.Count(NativeCall);
            civic = null;
            if (count == 1 && calls.Length == 0) return Replace(code, OpCodes.Ldarg_0);
            if (count == 0 && calls.Length == 1)
            {
                var method = (MethodInfo)calls[0].operand;
                if (method.ReturnType == typeof(JobHandle) && method.GetParameters().Length == 4 &&
                    method.GetParameters()[3].ParameterType == typeof(CarNavigationSystem))
                {
                    civic = method;
                    return code;
                }
            }
            Warn("Unknown CarNavigationSystem.OnUpdate layout.");
            return code;
        }

        private static IEnumerable<CodeInstruction> RouteOrdinary(IEnumerable<CodeInstruction> source)
        {
            var code = source.ToList();
            // CST schedules the original job at two mutually exclusive sites and its
            // own managed service job at a third site. Never wrap the latter.
            if (code.Count(NativeCall) == 2 &&
                code.Count(i => i.opcode == OpCodes.Call && i.operand is MethodInfo m &&
                    m.DeclaringType == typeof(JobChunkExtensions) &&
                    m.Name == nameof(JobChunkExtensions.ScheduleParallel) && m.IsGenericMethod &&
                    m.GetGenericArguments()[0].DeclaringType?.FullName == CivicType) == 1)
                return Replace(code, OpCodes.Ldarg_3);
            Warn("Unknown Civic Service Traffic scheduling layout.");
            return code;
        }

        private static IEnumerable<CodeInstruction> Replace(List<CodeInstruction> code, OpCode loadSystem)
        {
            var method = AccessTools.Method(typeof(Schedule), nameof(Partition)).MakeGenericMethod(NativeJob);
            foreach (var instruction in code)
            {
                if (NativeCall(instruction))
                {
                    instruction.opcode = loadSystem;
                    instruction.operand = null;
                    yield return instruction;
                    yield return new CodeInstruction(OpCodes.Call, method);
                }
                else yield return instruction;
            }
        }

        private sealed class Groups
        {
            internal SimulationSystem Simulation;
            internal bool Reported;
            internal readonly Dictionary<EntityQuery, Pair> BySource = new Dictionary<EntityQuery, Pair>();
        }

        private sealed class Pair
        {
            internal EntityQuery Ordinary, Selected;

            internal Pair(CarNavigationSystem system, EntityQuery source)
            {
                var ordinary = source.GetEntityQueryDescs();
                var selected = source.GetEntityQueryDescs();
                if (ordinary.Length != 1 || selected.Length != 1 ||
                    !ordinary[0].All.Any(t => t.TypeIndex == ComponentType.ReadOnly<UpdateFrame>().TypeIndex))
                    throw new InvalidOperationException("Unknown vehicle query.");
                var tag = ComponentType.ReadOnly<Recheck>();
                ordinary[0].None = ordinary[0].None.Append(tag).ToArray();
                selected[0].All = selected[0].All.Append(tag).ToArray();
                Ordinary = getQuery(system, ordinary);
                Selected = getQuery(system, selected);
                if (Ordinary == Selected || Ordinary == source || Selected == source)
                    throw new InvalidOperationException("Vehicle query split failed.");
            }
        }

        private static JobHandle Partition<T>(T native, EntityQuery source, JobHandle dependency,
            CarNavigationSystem system) where T : struct, IJobChunk
        {
            if (!Cache.TryGetValue(system, out var groups) || groups.Simulation == null)
                return native.ScheduleParallel(source, dependency);
            Pair pair;
            BypassLookup lookups = default;
            try
            {
                if (!groups.BySource.TryGetValue(source, out pair))
                {
                    pair = new Pair(system, source);
                    groups.BySource.Add(source, pair);
                }
                if (!pair.Selected.IsEmptyIgnoreFilter)
                {
                    var frame = new UpdateFrame(groups.Simulation.frameIndex % 16);
                    pair.Ordinary.SetSharedComponentFilter(frame);
                    pair.Selected.SetSharedComponentFilter(frame);
                    lookups = new BypassLookup(system);
                }
                else pair = null;
            }
            catch (Exception e)
            {
                groups.Simulation = null;
                Warn(e.Message);
                pair = null;
            }
            if (pair == null) return native.ScheduleParallel(source, dependency);

            // The jobs share writers. If the wrapper cannot be scheduled, run only
            // its partition natively and keep the dependency on the first job.
            var ordinary = native.ScheduleParallel(pair.Ordinary, dependency);
            JobHandle result;
            try { result = new SelectedJob<T> { Native = native, Lookups = lookups }.ScheduleParallel(pair.Selected, ordinary); }
            catch (Exception e)
            {
                groups.Simulation = null;
                Warn(e.Message);
                return native.ScheduleParallel(pair.Selected, ordinary);
            }
            if (!groups.Reported)
            {
                groups.Reported = true;
                Debug.Log("[JunctionFlow] Separate navigation job scheduled. CST=" + (civic != null));
            }
            return result;
        }

        private struct SelectedJob<T> : IJobChunk where T : struct, IJobChunk
        {
            public T Native;
            [Unity.Collections.ReadOnly] public BypassLookup Lookups;
            public void Execute(in ArchetypeChunk chunk, int index, bool useEnabledMask, in v128 enabledMask)
            {
                bool previous = Active;
                BypassLookup previousOverrides = Overrides;
                Overrides = Lookups;
                Active = true;
                try { Native.Execute(in chunk, index, useEnabledMask, in enabledMask); }
                finally
                {
                    Active = previous;
                    Overrides = previousOverrides;
                }
            }
        }
    }
}
