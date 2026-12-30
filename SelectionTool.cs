using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Rendering;
using Game.Tools;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Color = UnityEngine.Color;

namespace JunctionFlow
{
    // Picking a node never changes its rules. Only the separate panel action commits.
    public sealed partial class SelectionTool : ToolBaseSystem
    {
        public override string toolID => "JunctionFlow.Select";
        public override PrefabBase GetPrefab() => null;
        public override bool TrySetPrefab(PrefabBase prefab) => false;
        internal Entity Picked { get; private set; }
        internal bool Missed { get; private set; }
        internal bool Active => m_ToolSystem.activeTool == this;
        private OverlayRenderSystem overlay;

        protected override void OnCreate()
        {
            base.OnCreate();
            overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            IJobExtensions.EarlyJobInit<DrawJob>();
        }

        internal void Open()
        {
            if (Active || !Mod.Loaded) return;
            ResetPick(false);
            m_ToolSystem.activeTool = this;
        }

        internal void Close()
        {
            if (Active) m_ToolSystem.activeTool = m_DefaultToolSystem;
            ResetPick(false);
        }

        private void ResetPick(bool missed)
        {
            Picked = Entity.Null;
            Missed = missed;
        }

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            applyAction.shouldBeEnabled = true;
            cancelAction.shouldBeEnabled = true;
        }

        protected override void OnStopRunning()
        {
            ResetPick(false);
            base.OnStopRunning();
        }

        public override void InitializeRaycast()
        {
            // The base implementation preserves UI, debug and free camera exclusions.
            base.InitializeRaycast();
            m_ToolRaycastSystem.typeMask = TypeMask.Net;
            m_ToolRaycastSystem.netLayerMask = Layer.Road | Layer.PublicTransportRoad;
            m_ToolRaycastSystem.collisionMask = CollisionMask.OnGround | CollisionMask.Overground;
        }

        private bool Live(Entity e) => e != Entity.Null && EntityManager.Exists(e) &&
            !EntityManager.HasComponent<Deleted>(e) && !EntityManager.HasComponent<Temp>(e);

        private Entity Hit()
        {
            if (!m_HasFocus || !GetRaycastResult(out Entity owner, out RaycastHit hit)) return Entity.Null;
            if (Live(hit.m_HitEntity) && EntityManager.HasComponent<Node>(hit.m_HitEntity))
                return JunctionOverrides.Eligible(hit.m_HitEntity) ? hit.m_HitEntity : Entity.Null;
            if (!Live(owner)) return Entity.Null;
            if (EntityManager.HasComponent<Node>(owner))
                return JunctionOverrides.Eligible(owner) ? owner : Entity.Null;
            if (!EntityManager.HasComponent<Edge>(owner)) return Entity.Null;

            // At a wide junction the road surface sometimes reports the adjacent
            // segment. Take only the nearer end, never a distant eligible node.
            var edge = EntityManager.GetComponentData<Edge>(owner);
            if (!Live(edge.m_Start) || !Live(edge.m_End) ||
                !EntityManager.HasComponent<Node>(edge.m_Start) || !EntityManager.HasComponent<Node>(edge.m_End))
                return Entity.Null;
            float a = math.distancesq(hit.m_HitPosition, Position(edge.m_Start));
            float b = math.distancesq(hit.m_HitPosition, Position(edge.m_End));
            Entity nearest = a < b ? edge.m_Start : edge.m_End;
            return math.min(a,b) <= 24f * 24f && JunctionOverrides.Eligible(nearest) ? nearest : Entity.Null;
        }

        private float3 Position(Entity node) => EntityManager.GetComponentData<Node>(node).m_Position;

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            if (!Active) return inputDeps;
            if (!Mod.Loaded || cancelAction.WasPressedThisFrame())
            {
                Close();
                return inputDeps;
            }
            if (Picked != Entity.Null && (!Live(Picked) || !JunctionOverrides.Eligible(Picked))) ResetPick(true);
            Entity hover = Hit();
            if (m_HasFocus && applyAction.WasPressedThisFrame() &&
                (m_ToolRaycastSystem.raycastFlags & RaycastFlags.UIDisable) == 0)
            {
                Picked = hover;
                Missed = hover == Entity.Null;
            }

            if (Picked == Entity.Null && hover == Entity.Null) return inputDeps;
            var job = new DrawJob
            {
                Buffer = overlay.GetBuffer(out var previous),
                Pinned = Picked != Entity.Null,
                Position = Picked == Entity.Null ? default : Position(Picked),
                Applied = Picked != Entity.Null && JunctionOverrides.IsSelected(Picked),
                Preview = hover != Entity.Null && hover != Picked,
                Cursor = hover == Entity.Null ? default : Position(hover)
            };
            JobHandle draw = job.Schedule(JobHandle.CombineDependencies(previous, inputDeps));
            overlay.AddBufferWriter(draw);
            return draw;
        }

        private struct DrawJob : IJob
        {
            public OverlayRenderSystem.Buffer Buffer;
            public bool Pinned, Applied, Preview;
            public float3 Position, Cursor;
            public void Execute()
            {
                if (Pinned) Ring(Position, Applied ? new Color(.23f,.97f,.59f,1f) :
                    new Color(.16f,.78f,1f,1f), 20f);
                if (Preview) Ring(Cursor, new Color(1f,.91f,.55f,1f), 16f);
            }
            private void Ring(float3 p, Color color, float diameter)
            {
                var fill = color;
                fill.a = .16f;
                Buffer.DrawCircle(color, fill, 1.2f, OverlayRenderSystem.StyleFlags.Projected,
                    new float2(0,1), p + new float3(0,.2f,0), diameter);
            }
        }
    }
}
