using Colossal.UI.Binding;
using Game;
using Game.UI;
using Unity.Entities;

namespace JunctionFlow
{
    internal static class SelectionUI
    {
        internal static SelectionTool Tool;

        internal static void Install(UpdateSystem updates)
        {
            updates.UpdateAt<SelectionTool>(SystemUpdatePhase.ToolUpdate);
            updates.UpdateAt<SelectionPanel>(SystemUpdatePhase.UIUpdate);
        }

        internal static void Dispose()
        {
            if (Tool != null && Tool.World != null && Tool.World.IsCreated) Tool.Close();
            Tool = null;
        }
    }

    public sealed partial class SelectionPanel : UISystemBase
    {
        private const string Group = "JunctionFlow";
        private SelectionTool tool;
        private RawValueBinding state;
        private Entity picked;
        private int count;
        private bool active, enabled, applied, missed, failed;
        public override GameMode gameMode => GameMode.Game;

        protected override void OnCreate()
        {
            base.OnCreate();
            SelectionUI.Tool = tool = World.GetOrCreateSystemManaged<SelectionTool>();
            AddBinding(state = new RawValueBinding(Group, "selection", Write));
            AddBinding(new TriggerBinding<bool>(Group, "open", Open));
            AddBinding(new TriggerBinding<int,int,bool>(Group, "set", Set));
            AddBinding(new TriggerBinding<int>(Group, "clear", Clear));
        }

        protected override void OnDestroy()
        {
            if (SelectionUI.Tool == tool) SelectionUI.Tool = null;
            base.OnDestroy();
        }

        private void Open(bool show)
        {
            if (!Mod.Loaded) return;
            if (show) tool.Open();
            else tool.Close();
            Refresh();
        }

        // A delayed click must not toggle the next selection or a recycled entity.
        private void Set(int index, int version, bool desired)
        {
            if (!Mod.Loaded || !tool.Active || (desired && (!Mod.Enabled || Flow.Failed != 0))) return;
            Entity node = tool.Picked;
            if (node == Entity.Null || node.Index != index || node.Version != version ||
                !EntityManager.Exists(node) || !JunctionOverrides.Eligible(node)) return;
            if (JunctionOverrides.IsSelected(node) != desired) JunctionOverrides.Toggle(node);
            Refresh();
        }

        private void Clear(int expected)
        {
            if (!Mod.Loaded || !tool.Active || expected <= 0 || JunctionOverrides.Count != expected) return;
            JunctionOverrides.Clear();
            Refresh();
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();
            if (active || tool.Active) Refresh();
        }

        private void Refresh()
        {
            bool open = Mod.Loaded && tool.Active;
            Entity node = open ? tool.Picked : Entity.Null;
            bool marked = node != Entity.Null && EntityManager.Exists(node) && JunctionOverrides.IsSelected(node);
            bool invalid = open && tool.Missed;
            bool problem = Flow.Failed != 0;
            int total = open ? JunctionOverrides.Count : 0;
            if (active == open && node == picked && enabled == Mod.Enabled && marked == applied &&
                invalid == missed && total == count && problem == failed) return;
            active = open;
            picked = node;
            enabled = Mod.Enabled;
            applied = marked;
            missed = invalid;
            failed = problem;
            count = total;
            state.Update();
        }

        private void Write(IJsonWriter w)
        {
            w.TypeBegin("JunctionFlow.Selection");
            w.PropertyName("open"); w.Write(active);
            w.PropertyName("id"); w.Write(picked == Entity.Null ? -1 : picked.Index);
            w.PropertyName("version"); w.Write(picked.Version);
            w.PropertyName("applied"); w.Write(applied);
            w.PropertyName("enabled"); w.Write(enabled);
            w.PropertyName("failed"); w.Write(failed);
            w.PropertyName("missed"); w.Write(missed);
            w.PropertyName("count"); w.Write(count);
            w.TypeEnd();
        }
    }
}
