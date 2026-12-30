using Game;
using Game.Common;
using Game.Net;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Debug = UnityEngine.Debug;

namespace JunctionFlow
{
    // Allow up to eight simulation ticks before barrier playback. The command buffer plays
    // back outside the running vehicle job. The tag contains no saved state.
    public sealed partial class ApproachSystem : GameSystemBase
    {
        private EndFrameBarrier barrier;
        private SimulationSystem simulation;
        private EntityQuery cars, tagged;
        private int previous, errors, reports, lastManual, lastGuarded, lastUnknown;
        protected override void OnCreate()
        {
            base.OnCreate();
            barrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            cars = GetEntityQuery(new EntityQueryDesc {
                All = new[] { ComponentType.ReadOnly<Car>(), ComponentType.ReadOnly<CarCurrentLane>(),
                    ComponentType.ReadOnly<CarNavigationLane>(), ComponentType.ReadOnly<UpdateFrame>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Bicycle>(), ComponentType.ReadOnly<Ambulance>(),
                    ComponentType.ReadOnly<FireEngine>(), ComponentType.ReadOnly<PoliceCar>() }
            });
            tagged = GetEntityQuery(ComponentType.ReadOnly<Recheck>());
            JobChunkExtensions.EarlyJobInit<SelectJob>();
        }
        protected override void OnUpdate()
        {
            if (!Mod.Loaded || !Mod.Enabled || Flow.Failed != 0)
            {
                if (Flow.Failed != 0 && errors++ == 0)
                    Debug.LogWarning("[JunctionFlow] Disabled after an invalid navigation lookup.");
                if (!tagged.IsEmptyIgnoreFilter) barrier.CreateCommandBuffer().RemoveComponent<Recheck>(tagged,EntityQueryCaptureMode.AtPlayback);
                return;
            }
            uint frame = simulation.frameIndex;
            if (reports < 4 && (frame & 2047) == 0 && (previous != Flow.Accepted ||
                lastManual != Flow.Manual || lastGuarded != Flow.Guarded || lastUnknown != Flow.Unknown))
            {
                previous = Flow.Accepted; lastManual = Flow.Manual; reports++;
                lastGuarded = Flow.Guarded; lastUnknown = Flow.Unknown;
                Debug.Log("[JunctionFlow] frame=" + frame + " reviewed=" + Flow.Reviewed +
                    " auto=" + (previous - lastManual) + " manual=" + lastManual +
                    " guarded=" + lastGuarded + " unknown=" + lastUnknown);
            }
            cars.SetSharedComponentFilter(new UpdateFrame((frame + 8) % 16));
            var job = new SelectJob {
                Entities = GetEntityTypeHandle(), Tags = GetComponentTypeHandle<Recheck>(true),
                Current = GetComponentTypeHandle<CarCurrentLane>(true),
                Overrides = new BypassLookup(this),
                HasMarks = JunctionOverrides.State != null && !JunctionOverrides.State.Marked.IsEmptyIgnoreFilter,
                Layouts = GetBufferTypeHandle<LayoutElement>(true),
                Nav = GetBufferTypeHandle<CarNavigationLane>(true),
                Signals = GetComponentLookup<LaneSignal>(true),
                Lanes = GetComponentLookup<CarLane>(true), Curves = GetComponentLookup<Curve>(true),
                Commands = barrier.CreateCommandBuffer().AsParallelWriter()
            };
            Dependency = job.ScheduleParallel(cars, Dependency);
            barrier.AddJobHandleForProducer(Dependency);
        }

        private struct SelectJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle Entities;
            [ReadOnly] public BufferTypeHandle<LayoutElement> Layouts;
            [ReadOnly] public BypassLookup Overrides;
            public bool HasMarks;
            [ReadOnly] public ComponentTypeHandle<Recheck> Tags;
            [ReadOnly] public ComponentTypeHandle<CarCurrentLane> Current;
            [ReadOnly] public BufferTypeHandle<CarNavigationLane> Nav;
            [ReadOnly] public ComponentLookup<LaneSignal> Signals;
            [ReadOnly] public ComponentLookup<CarLane> Lanes;
            [ReadOnly] public ComponentLookup<Curve> Curves;
            public EntityCommandBuffer.ParallelWriter Commands;

            public void Execute(in ArchetypeChunk chunk, int key, bool useMask, in v128 mask)
            {
                var entities = chunk.GetNativeArray(Entities);
                var current = chunk.GetNativeArray(ref Current);
                var paths = chunk.GetBufferAccessor(ref Nav);
                bool has = chunk.Has(ref Tags);
                bool layout = chunk.Has(ref Layouts);
                if (!has && layout && !HasMarks) return;
                for (int i=0; i<chunk.Count; i++)
                {
                    bool needs = (HasMarks && ApproachingSelected(paths[i])) ||
                        (!layout && Eligible(current[i], paths[i]));
                    if (has == needs) continue;
                    if (needs) Commands.AddComponent<Recheck>(key,entities[i]);
                    else Commands.RemoveComponent<Recheck>(key,entities[i]);
                }
            }

            // Include the short upstream approach. CheckSpace may run on a
            // future connector before the front axle has reached the last link.
            private bool ApproachingSelected(DynamicBuffer<CarNavigationLane> nav)
            {
                for (int j=0; j<4 && j<nav.Length; ++j)
                {
                    Entity lane = nav[j].m_Lane;
                    if (Signals.HasComponent(lane) && Overrides.Contains(lane)) return true;
                }
                return false;
            }

            private bool Eligible(CarCurrentLane current, DynamicBuffer<CarNavigationLane> nav)
            {
                if (nav.Length < 4 || current.m_ChangeLane != Entity.Null) return false;
                Entity lane = nav[0].m_Lane;
                if (!Signals.HasComponent(lane) || !Lanes.TryGetComponent(lane, out var road) ||
                    !Flow.Through(road.m_Flags) || !Curves.TryGetComponent(lane, out var crossing) ||
                    !Curves.TryGetComponent(nav[1].m_Lane, out var exit)) return false;
                return Flow.ShortExit(crossing.m_Length,exit.m_Length);
            }
        }
    }
}
