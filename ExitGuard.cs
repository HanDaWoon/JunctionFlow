using Colossal.Mathematics;
using Game.Net;
using Game.Simulation;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace JunctionFlow
{
    // Runs only after a native refusal on a selected green connector. A fresh
    // decision for this path avoids latching a junction or blocking a sibling lane.
    internal static class ExitGuard
    {
        internal enum Status { Open, Blocked, Unknown }
        private const float Gap = 1.5f;
        private const float Stopped = 1f;
        private const float Crawling = 2f;

        private struct Body
        {
            internal Entity Id, Root;
            internal float Rear, Size, Speed;
        }

        // A single car rolling through a turn isn't a queue. Two slow vehicles
        // close together can be a queue even when neither has stopped completely.
        internal static bool NoRoom(float needed, float reserved, float rear, float speed, bool slowPair) =>
            rear < needed + Gap + reserved && (speed <= Stopped || (slowPair && speed <= Crawling));

        // A lane change may leave a parallel vehicle in both LaneObject buffers.
        // Its entire oriented box must have cleared our corridor. Keep anything
        // turning, coming back, or projected at the end of a short link.
        internal static bool ClearToSide(float side, float lateralSpeed, float facing, float halfWidth,
            float halfLength, float ownWidth)
        {
            if (!(facing >= .98f && side * lateralSpeed >= 0f && halfWidth > 0f && ownWidth > 0f))
                return false;
            float extent = halfWidth + halfLength * math.sqrt(math.max(0f, 1f - facing * facing));
            return math.abs(side) >= extent + math.max(2.5f, ownWidth + .75f);
        }

        internal static Status Inspect(ref CarLaneSpeedIterator it, Entity connector, float2 part,
            NativeArray<CarNavigationLane> path)
        {
            if (path.Length == 0 || !math.all(math.isfinite(part)) || part.x < 0f || part.y > 1f ||
                !it.m_CurveData.TryGetComponent(connector, out var crossing) ||
                !RequiredSpace(ref it, out float size)) return Status.Unknown;

            FixedList512Bytes<Body> bodies = default;
            float distance = 0f;
            float3 end = MathUtils.Position(crossing.m_Bezier, part.y);
            float limit = math.max(40f, size + 24f);
            bool slow = false;
            // Follow only the actual exit and its short continuations. Never jump
            // across an unrelated lane or look through another controlled crossing.
            for (int i = 0; i < math.min(path.Length, 3) && distance < limit; i++)
            {
                Entity lane = path[i].m_Lane;
                float2 span = path[i].m_CurvePosition;
                if (lane == connector || !it.m_CurveData.TryGetComponent(lane, out var curve) ||
                    !it.m_CarLaneData.HasComponent(lane) || !math.all(math.isfinite(span)) ||
                    span.x == span.y || span.x < 0f || span.y < 0f || span.x > 1f || span.y > 1f ||
                    !(math.distancesq(end, MathUtils.Position(curve.m_Bezier, span.x)) <= 4f))
                {
                    if (i == 0) return Status.Unknown;
                    break;
                }
                if (i > 0 && it.m_LaneSignalData.HasComponent(lane)) break;
                if (!Collect(ref it, lane, curve, span, distance, limit, ref bodies, ref slow))
                    return Status.Unknown;
                distance += Length(curve, span.x, span.y);
                end = MathUtils.Position(curve.m_Bezier, span.y);
            }

            // Count a car already committed to this movement against the same
            // downstream space. It cannot establish a queue merely by moving away.
            float length = Length(crossing, part.x, part.y);
            if (!Collect(ref it, connector, crossing, part, -length, limit, ref bodies, ref slow))
                return Status.Unknown;
            if (!slow) return Status.Open;

            // Reserve each physical part, but just one following gap per rig.
            // The first part in the buffer need not be the rearmost one.
            uint gaps = 0;
            for (int i = 0; i < bodies.Length; ++i)
            {
                uint bit = 1u << i;
                for (int j = 0; j < i; ++j)
                {
                    if ((gaps & (1u << j)) == 0 || bodies[i].Root != bodies[j].Root) continue;
                    if (bodies[i].Rear < bodies[j].Rear) gaps &= ~(1u << j);
                    else bit = 0;
                    break;
                }
                gaps |= bit;
            }
            for (int i = 0; i < bodies.Length; ++i)
            {
                Body tail = bodies[i];
                if (tail.Speed > Crawling) continue;
                float reserved = 0f;
                bool pair = false;
                for (int j = 0; j < bodies.Length; ++j)
                {
                    if (j == i) continue;
                    Body other = bodies[j];
                    if (other.Rear < tail.Rear)
                        reserved += other.Size + ((gaps & (1u << j)) != 0 ? Gap : 0f);
                    if (other.Root != tail.Root && other.Speed <= Crawling && math.abs(other.Rear - tail.Rear) <=
                        (other.Rear < tail.Rear ? other.Size : tail.Size) + 6f) pair = true;
                }
                if (NoRoom(size, reserved, tail.Rear, tail.Speed, pair)) return Status.Blocked;
            }
            return Status.Open;
        }

        private static float Length(Curve curve, float a, float b) =>
            (a == 0f && b == 1f) ? curve.m_Length :
                MathUtils.Length(curve.m_Bezier, new Bounds1(math.min(a,b), math.max(a,b)));

        private static bool RequiredSpace(ref CarLaneSpeedIterator it, out float size)
        {
            var bounds = it.m_PrefabObjectGeometry.m_Bounds;
            size = bounds.max.z - bounds.min.z;
            if (!(size > 0f && math.isfinite(size))) return false;
            if (!Schedule.Overrides.TryLayout(it.m_Entity, out var parts)) return true;
            for (int i = 0; i < parts.Length; i++)
            {
                Entity part = parts[i].m_Vehicle;
                if (part == it.m_Entity) continue;
                if (!it.m_PrefabRefData.TryGetComponent(part, out var prefab) ||
                    !it.m_PrefabObjectGeometryData.TryGetComponent(prefab.m_Prefab, out var geometry)) return false;
                float extra = geometry.m_Bounds.max.z - geometry.m_Bounds.min.z;
                if (!(extra > 0f && math.isfinite(extra))) return false;
                size += extra;
            }
            return true;
        }

        private static bool Collect(ref CarLaneSpeedIterator it, Entity lane, Curve curve, float2 span,
            float origin, float limit, ref FixedList512Bytes<Body> bodies, ref bool slow)
        {
            if (!it.m_LaneObjectData.TryGetBuffer(lane, out var traffic)) return false;
            float spanLength = Length(curve,span.x,span.y);
            if (!(spanLength > 0f && math.isfinite(spanLength))) return false;
            for (int i = 0; i < traffic.Length; i++)
            {
                Entity id = traffic[i].m_LaneObject;
                Entity root = it.m_ControllerData.TryGetComponent(id, out var owner) && owner.m_Controller != Entity.Null
                    ? owner.m_Controller : id;
                if (id == it.m_Entity || root == it.m_Entity || !it.m_CarData.HasComponent(root) ||
                    it.m_UnspawnedData.HasComponent(id)) continue;
                if (!it.m_TransformData.TryGetComponent(id, out var transform) ||
                    !it.m_MovingData.TryGetComponent(id, out var motion) ||
                    !it.m_PrefabRefData.TryGetComponent(id, out var prefab) ||
                    !it.m_PrefabObjectGeometryData.TryGetComponent(prefab.m_Prefab, out var geometry)) return false;

                // LaneObject stores navigation targets, not bumper positions.
                // Project the physical center onto this curve, including turns.
                var bezier = curve.m_Bezier;
                float3 pos = transform.m_Position;
                float2 range = new float2(math.min(span.x,span.y), math.max(span.x,span.y));
                MathUtils.Distance(bezier, pos, range, out float t);
                float3 axis = math.normalizesafe(MathUtils.Tangent(bezier,t)) * math.sign(span.y - span.x);
                float facing = math.dot(math.forward(transform.m_Rotation), axis);
                if (facing < 0f) continue;
                float3 delta = pos - MathUtils.Position(bezier,t);
                float offset = math.dot(delta, axis);
                float center = Length(curve,span.x,t) + offset;
                var box = geometry.m_Bounds;
                float size = box.max.z - box.min.z;
                float speed = math.length(motion.m_Velocity);
                float rear = origin + center + box.min.z;
                if (!math.isfinite(rear) || !math.isfinite(speed) || !(size > 0 && math.isfinite(size)) ||
                    !(math.lengthsq(axis) > .5f)) return false;
                if (rear >= limit || center + box.max.z <= 0f || center + box.min.z >= spanLength) continue;
                if (origin < 0f && center <= 0f) continue;
                if (facing >= .98f && t > range.x && t < range.y)
                {
                    var own = it.m_PrefabObjectGeometry.m_Bounds;
                    float3 side = math.normalizesafe(new float3(axis.z, 0f, -axis.x));
                    if (ClearToSide(math.dot(delta, side), math.dot(motion.m_Velocity, side), facing,
                        math.max(math.abs(box.min.x), math.abs(box.max.x)),
                        math.max(math.abs(box.min.z), math.abs(box.max.z)),
                        math.max(math.abs(own.min.x), math.abs(own.max.x)))) continue;
                }
                bool seen = false;
                for (int j = 0; j < bodies.Length; ++j)
                    if (bodies[j].Id == id) { seen = true; break; }
                if (seen) continue;
                if (bodies.Length == bodies.Capacity) return false;
                // A truck just starting on green in the near half of a crossing
                // consumes space ahead but is not evidence of a blocked exit.
                if (origin < 0f && center < -.5f * origin) speed = float.PositiveInfinity;
                bodies.Add(new Body { Id = id, Root = root, Rear = rear, Size = size, Speed = speed });
                if (speed <= Crawling) slow = true;
            }
            return true;
        }
    }
}
