using System;
using System.Collections.Generic;
using System.Reflection;
using Colossal;
using Colossal.IO.AssetDatabase;
using Colossal.Localization;
using Game;
using Game.Modding;
using Game.SceneFlow;
using Game.Simulation;
using HarmonyLib;
using UnityEngine;

[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
namespace JunctionFlow
{
    public sealed class Mod : IMod
    {
        private Harmony harmony;
        private Settings settings;
        private LocalizationManager manager;
        private Locale ko, en;
        internal static volatile bool Enabled;
        internal static volatile bool Loaded;

        public void OnLoad(UpdateSystem updates)
        {
            try
            {
                settings = new Settings(this);
                settings.RegisterInOptionsUI();
                manager = GameManager.instance.localizationManager;
                manager.AddSource("ko-KR", ko = new Locale(settings, true));
                manager.AddSource("en-US", en = new Locale(settings, false));
                AssetDatabase.global.LoadSettings(nameof(JunctionFlow), settings, new Settings(this));
                Enabled = settings.GreenFlow;
                harmony = new Harmony("local.cities2.junctionflow");
                Flow.Install(harmony);
                Schedule.Install(harmony);
                updates.UpdateAt<JunctionState>(SystemUpdatePhase.PreTool);
                SelectionUI.Install(updates);
                updates.UpdateAfter<ApproachSystem, CarNavigationSystem>(SystemUpdatePhase.GameSimulation);
                Loaded = true;
                Debug.Log("[JunctionFlow] 1.1.0 enabled=" + Enabled);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[JunctionFlow] Not activated. " + e);
                OnDispose();
            }
        }

        public void OnDispose()
        {
            Loaded = false;
            Enabled = false;
            SelectionUI.Dispose();
            harmony?.UnpatchAll(harmony.Id);
            harmony = null;
            if (ko != null) manager.RemoveSource("ko-KR", ko);
            if (en != null) manager.RemoveSource("en-US", en);
            ko = en = null;
            settings?.UnregisterInOptionsUI();
            settings = null;
        }
    }

    [FileLocation(nameof(JunctionFlow))]
    public sealed class Settings : ModSetting
    {
        private bool greenFlow;
        public bool GreenFlow
        {
            get => greenFlow;
            set { greenFlow = value; Mod.Enabled = value; }
        }
        public Settings(IMod mod) : base(mod) { SetDefaults(); }
        public override void SetDefaults() => GreenFlow = true;
    }

    internal sealed class Locale : IDictionarySource
    {
        private readonly Settings settings;
        private readonly bool korean;
        internal Locale(Settings option, bool ko) { settings = option; korean = ko; }
        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors,
            Dictionary<string, int> counts)
        {
            const string key = nameof(Settings.GreenFlow);
            return new Dictionary<string,string>
            {
                [settings.GetSettingsLocaleID()] = "Junction Flow",
                [settings.GetOptionTabLocaleID("General")] = korean ? "일반" : "General",
                [settings.GetOptionLabelLocaleID(key)] = korean ? "교차로 자동 보정 및 수동 설정 사용" : "Enable automatic and selected junction rules",
                [settings.GetOptionDescLocaleID(key)] = korean
                    ? "짧은 출구의 직진 차량을 자동으로 보정합니다. 직접 선택한 교차로에서는 녹색 신호일 때 출구 공간 검사를 생략합니다. 이 옵션을 끄면 선택한 위치를 유지한 채 두 기능이 중지됩니다."
                    : "Recheck short exits automatically and skip the exit space check on green at selected junctions. Turn off to suspend both rules while keeping your selections."
            };
        }
        public void Unload() {}
    }
}
