using System;
using System.Threading;
using Game.Net;
using Game.Objects;
using Game.Simulation;
using Game.Vehicles;
using HarmonyLib;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Flags = Game.Net.CarLaneFlags;

namespace JunctionFlow
{
    internal static class Flow
    {
        internal static int Failed, Reviewed, Accepted, Manual, Guarded, Unknown;
        internal static bool CanBypass(Flags flags) =>
            (flags & (Flags.TrafficLights | Flags.Stop | Flags.LevelCrossing | Flags.Forbidden |
                Flags.Roundabout | Flags.Runway | Flags.Approach)) == Flags.TrafficLights;

        internal static bool ManualSignal(Flags flags, LaneSignalType phase, LaneSignalFlags signal, bool selected) =>
            selected && phase == LaneSignalType.Go && (signal & LaneSignalFlags.Physical) == 0 && CanBypass(flags);

        private const Flags Excluded = Flags.Stop | Flags.LevelCrossing | Flags.Roundabout | Flags.Forbidden |
            Flags.Twoway | Flags.Unsafe | Flags.TurnLeft | Flags.TurnRight | Flags.UTurnLeft | Flags.UTurnRight |
            Flags.SideConnection | Flags.GentleTurnLeft | Flags.GentleTurnRight | Flags.Runway;
        private const Flags Straight = Flags.TrafficLights | Flags.Forward;
        internal static bool Through(Flags flags) =>
            (flags & (Straight | Excluded | Flags.Yield | Flags.Approach)) == Straight;
        internal static bool ShortExit(float length, float exit) =>
            length >= 25 && length <= 95 && exit >= 7 && exit <= 24 && length >= 1.6f * exit;

        internal static void Install(Harmony harmony)
        {
            Failed = Reviewed = Accepted = Manual = Guarded = Unknown = 0;
            var target = AccessTools.Method(typeof(CarLaneSpeedIterator), "CheckSpace", new[] {
                typeof(Entity), typeof(float2), typeof(NativeArray<CarNavigationLane>), typeof(Entity).MakeByRefType() });
            if (target == null || target.ReturnType != typeof(bool)) throw new MissingMethodException("CheckSpace");
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(Flow), nameof(Reconsider)));
        }

        private static void Reconsider(ref CarLaneSpeedIterator __instance, Entity __0, float2 __1,
            NativeArray<CarNavigationLane> __2, ref Entity __3, ref bool __result)
        {
            if (__result || !Schedule.Active || !Mod.Enabled || !Mod.Loaded || Failed != 0) return;
            try
            {
                Interlocked.Increment(ref Reviewed);
                // Re-read the live lane owner here. A tag only chooses the job and
                // never grants an exception on a later intersection or a changed route.
                if (UserSelected(ref __instance, __0, __1))
                {
                    // A blocked or unreadable exit keeps the game's original refusal
                    // and blocker. Never fall through to the automatic exception.
                    var exit = ExitGuard.Inspect(ref __instance, __0, __1, __2);
                    if (exit != ExitGuard.Status.Open)
                    {
                        if (exit == ExitGuard.Status.Blocked) Interlocked.Increment(ref Guarded);
                        else Interlocked.Increment(ref Unknown);
                        return;
                    }
                    Interlocked.Increment(ref Manual);
                }
                else if (Schedule.Overrides.HasLayout(__instance.m_Entity) ||
                    !Clear(ref __instance, __0, __1, __2, __3)) return;
                __result = true;
                __3 = Entity.Null;
                Interlocked.Increment(ref Accepted);
            }
            catch (Exception) { Interlocked.Exchange(ref Failed, 1); }
        }

        private static bool UserSelected(ref CarLaneSpeedIterator it, Entity lane, float2 part)
        {
            if (it.m_IsBicycle || !(part.y > part.x) || !Schedule.Overrides.Contains(lane) ||
                !it.m_LaneSignalData.TryGetComponent(lane, out var signal) ||
                !it.m_CarLaneData.TryGetComponent(lane, out var road) ||
                !it.m_CarData.TryGetComponent(it.m_Entity, out var car) ||
                (car.m_Flags & CarFlags.Emergency) != 0) return false;
            return ManualSignal(road.m_Flags, signal.m_Signal, signal.m_Flags, true);
        }

        private static bool Clear(ref CarLaneSpeedIterator it, Entity lane, float2 part,
            NativeArray<CarNavigationLane> path, Entity blocker)
        {
            if (blocker == Entity.Null || it.m_IsBicycle || path.Length < 3 ||
                part.x > 0.001f || part.y < .99f || it.m_Entity == blocker ||
                !it.m_LaneSignalData.TryGetComponent(lane, out var signal) || signal.m_Signal != LaneSignalType.Go ||
                (signal.m_Flags & LaneSignalFlags.Physical) != 0 ||
                !it.m_CarLaneData.TryGetComponent(lane, out var connection) || !Through(connection.m_Flags) ||
                !it.m_CurveData.TryGetComponent(lane, out var shape) ||
                !it.m_CarData.TryGetComponent(it.m_Entity, out var car) || (car.m_Flags & CarFlags.Emergency) != 0 ||
                !it.m_TransformData.TryGetComponent(it.m_Entity, out var self)) return false;
            var exit = path[0];
            var merge = path[1];
            if (exit.m_CurvePosition.x != 0 || exit.m_CurvePosition.y < .99f || merge.m_CurvePosition.x != 0 ||
                merge.m_CurvePosition.y < .99f || path[2].m_CurvePosition.x != 0 ||
                !it.m_CurveData.TryGetComponent(exit.m_Lane, out var link) || !ShortExit(shape.m_Length, link.m_Length) ||
                !it.m_CarLaneData.TryGetComponent(exit.m_Lane, out var approach) ||
                (approach.m_Flags & (Flags.Approach | Flags.TrafficLights | Excluded | Flags.Yield)) != Flags.Approach ||
                !it.m_CarLaneData.TryGetComponent(merge.m_Lane, out var after) ||
                (after.m_Flags & (Flags.Forward | Flags.TrafficLights | Excluded | Flags.Approach)) != Flags.Forward ||
                it.m_LaneSignalData.HasComponent(merge.m_Lane) ||
                !it.m_CurveData.TryGetComponent(merge.m_Lane, out var beyond) ||
                !it.m_CarLaneData.TryGetComponent(path[2].m_Lane, out var tailLane) ||
                (tailLane.m_Flags & (Excluded | Flags.TrafficLights | Flags.Yield)) != 0 ||
                !it.m_CurveData.TryGetComponent(path[2].m_Lane, out var tail) ||
                !(tail.m_Length * path[2].m_CurvePosition.y >= 14f) ||
                math.distancesq(beyond.m_Bezier.d, tail.m_Bezier.a) > 1f) return false;
            float3 axis = math.normalizesafe(shape.m_Bezier.d - shape.m_Bezier.a);
            float distance = math.dot(shape.m_Bezier.a - self.m_Position, axis);
            if (!(distance >= 0 && distance <= 36) ||
                math.lengthsq(shape.m_Bezier.a - self.m_Position - axis*distance) > 3f ||
                math.dot(math.forward(self.m_Rotation), axis) < .95f ||
                math.distancesq(shape.m_Bezier.d,link.m_Bezier.a) > 1f ||
                math.distancesq(link.m_Bezier.d,beyond.m_Bezier.a) > 1f ||
                math.dot(math.normalizesafe(beyond.m_Bezier.d - beyond.m_Bezier.a),axis) < .87f) return false;

            // Check the entire through lane. A trailer counts at its own rear,
            // never at the tractor. The frontmost candidate still goes through
            // the game's regular following, signal and overlap tests.
            if (!it.m_LaneObjectData.TryGetBuffer(lane, out var line) ||
                !it.m_LaneObjectData.TryGetBuffer(exit.m_Lane, out var outflow) ||
                !it.m_LaneObjectData.TryGetBuffer(merge.m_Lane, out var next) ||
                !it.m_LaneObjectData.TryGetBuffer(path[2].m_Lane,out var downstream)) return false;
            Entity lead = Parent(ref it, blocker);
            bool found = false;
            float size = it.m_PrefabObjectGeometry.m_Bounds.max.z - it.m_PrefabObjectGeometry.m_Bounds.min.z;
            for (int i = 0; i < line.Length; i++)
            {
                Entity obj = line[i].m_LaneObject;
                Entity owner = Parent(ref it, obj);
                if (owner == it.m_Entity) continue;
                if (!it.m_CarData.HasComponent(owner) ||
                    !it.m_TransformData.TryGetComponent(obj, out var vehicle) ||
                    !it.m_MovingData.TryGetComponent(obj, out var velocity) ||
                    !it.m_PrefabRefData.TryGetComponent(obj,out var asset) ||
                    !it.m_PrefabObjectGeometryData.TryGetComponent(asset.m_Prefab,out var geometry) ||
                    math.dot(math.forward(vehicle.m_Rotation),axis) < .94f) return false;
                float progress = math.dot(vehicle.m_Position - shape.m_Bezier.a, axis);
                float speed = math.dot(velocity.m_Velocity, axis);
                float rear = progress + geometry.m_Bounds.min.z;
                float gap = rear + distance - it.m_PrefabObjectGeometry.m_Bounds.max.z;
                if (!CanRelease(shape.m_Length,link.m_Length,size,rear,gap,speed,it.m_CurrentSpeed)) return false;
                if (owner == lead) found = true;
            }
            if (!found) return false;
            for (int i=0;i<outflow.Length;i++)
                if (!MovingAway(ref it,outflow[i].m_LaneObject,axis,6f)) return false;
            for (int i=0;i<next.Length;i++)
                if (!MovingAway(ref it,next[i].m_LaneObject,axis,5f)) return false;
            for (int i=0;i<downstream.Length;i++)
            {
                Entity obj = downstream[i].m_LaneObject;
                if (!it.m_TransformData.TryGetComponent(obj,out var t)) return false;
                if (math.dot(t.m_Position - beyond.m_Bezier.d,axis) < 24f && !MovingAway(ref it,obj,axis,4f)) return false;
            }
            return true;
        }

        private static Entity Parent(ref CarLaneSpeedIterator it, Entity vehicle) =>
            it.m_ControllerData.TryGetComponent(vehicle,out var owner) && owner.m_Controller!=Entity.Null
                ? owner.m_Controller : vehicle;

        private static bool MovingAway(ref CarLaneSpeedIterator it, Entity obj, float3 axis, float limit) =>
            it.m_MovingData.TryGetComponent(obj,out var moving) && math.dot(moving.m_Velocity,axis) >= limit;

        internal static bool CanRelease(float length, float exit, float size, float rear, float gap, float speed, float own)
        {
            if (!(size > 1 && size + 1f <= exit && rear >= 5 && rear <= length && speed >= 6 &&
                own >= 0 && gap >= math.max(8f,1.1f*own) && speed >= .8f*own)) return false;
            // Even after allowing for slowing, the lead vehicle's rear must
            // clear the far stop line by at least our full length plus 1 m.
            float horizon = math.clamp(length / math.max(own+5f,12f), 1.2f, 3.25f);
            return rear + .85f*speed*horizon >= length + size + 1f;
        }
    }
}
