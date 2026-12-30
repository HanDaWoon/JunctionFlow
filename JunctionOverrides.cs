using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Flags = Game.Net.CarLaneFlags;

namespace JunctionFlow
{
    // City-local, saved on the actual intersection. The entity remapping performed
    // by the game keeps it separate from identically located roads in other cities.
    public struct BypassExitCheck : IComponentData, IEmptySerializable { }

    internal struct BypassLookup
    {
        [ReadOnly] private ComponentLookup<Owner> owners;
        [ReadOnly] private ComponentLookup<NodeLane> nodes;
        [ReadOnly] private ComponentLookup<BypassExitCheck> marks;
        [ReadOnly] private ComponentLookup<TrafficLights> signals;
        [ReadOnly] private ComponentLookup<Deleted> removed;
        [ReadOnly] private ComponentLookup<Temp> editing;
        [ReadOnly] private BufferLookup<LayoutElement> layouts;

        internal BypassLookup(ComponentSystemBase system)
        {
            owners = system.GetComponentLookup<Owner>(true);
            nodes = system.GetComponentLookup<NodeLane>(true);
            marks = system.GetComponentLookup<BypassExitCheck>(true);
            signals = system.GetComponentLookup<TrafficLights>(true);
            removed = system.GetComponentLookup<Deleted>(true);
            editing = system.GetComponentLookup<Temp>(true);
            layouts = system.GetBufferLookup<LayoutElement>(true);
        }

        internal bool HasLayout(Entity car) => layouts.HasBuffer(car);
        internal bool TryLayout(Entity car, out DynamicBuffer<LayoutElement> parts) =>
            layouts.TryGetBuffer(car, out parts);

        internal bool Contains(Entity lane)
        {
            if (!nodes.HasComponent(lane) || !owners.TryGetComponent(lane, out var owner) ||
                !marks.HasComponent(owner.m_Owner)) return false;
            return signals.HasComponent(owner.m_Owner) &&
                !removed.HasComponent(owner.m_Owner) && !editing.HasComponent(owner.m_Owner) &&
                !removed.HasComponent(lane) && !editing.HasComponent(lane);
        }
    }

    internal static class JunctionOverrides
    {
        internal static JunctionState State;
        internal static int Count => State == null ? 0 : State.Marked.CalculateEntityCount();

        internal static bool IsSelected(Entity node) =>
            State != null && node != Entity.Null && State.EntityManager.HasComponent<BypassExitCheck>(node);

        internal static bool Eligible(Entity node)
        {
            if (State == null || node == Entity.Null) return false;
            var em = State.EntityManager;
            if (!em.HasComponent<Node>(node) || !em.HasComponent<TrafficLights>(node) ||
                !em.HasBuffer<SubLane>(node) || em.HasComponent<Temp>(node) ||
                em.HasComponent<Deleted>(node)) return false;
            var lanes = em.GetBuffer<SubLane>(node, true);
            for (var i = 0; i < lanes.Length; ++i)
            {
                Entity lane = lanes[i].m_SubLane;
                if (em.HasComponent<NodeLane>(lane) && em.HasComponent<LaneSignal>(lane) &&
                    em.HasComponent<CarLane>(lane) && !em.HasComponent<MasterLane>(lane) &&
                    !em.HasComponent<Temp>(lane) && !em.HasComponent<Deleted>(lane) &&
                    (em.GetComponentData<LaneSignal>(lane).m_Flags & LaneSignalFlags.Physical) == 0 &&
                    Flow.CanBypass(em.GetComponentData<CarLane>(lane).m_Flags))
                    return true;
            }
            return false;
        }

        internal static bool Toggle(Entity node)
        {
            if (!Mod.Loaded || State == null) return false;
            var em = State.EntityManager;
            if (IsSelected(node))
            {
                em.RemoveComponent<BypassExitCheck>(node);
                return false;
            }
            if (!Mod.Enabled || !Eligible(node) || Flow.Failed != 0) return false;
            em.AddComponent<BypassExitCheck>(node);
            return IsSelected(node);
        }

        internal static void Clear()
        {
            if (State != null && !State.Marked.IsEmptyIgnoreFilter)
                State.EntityManager.RemoveComponent<BypassExitCheck>(State.Marked);
        }
    }

    public sealed partial class JunctionState : GameSystemBase
    {
        internal EntityQuery Marked;
        protected override void OnCreate()
        {
            base.OnCreate();
            Marked = GetEntityQuery(new EntityQueryDesc {
                All = new[] { ComponentType.ReadOnly<BypassExitCheck>(), ComponentType.ReadOnly<Node>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() }
            });
            JunctionOverrides.State = this;
        }
        protected override void OnDestroy()
        {
            if (JunctionOverrides.State == this) JunctionOverrides.State = null;
            base.OnDestroy();
        }
        protected override void OnUpdate() { }
    }
}
