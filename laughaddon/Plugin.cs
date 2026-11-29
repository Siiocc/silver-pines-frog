using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace FrogLaugh
{
    /// <summary>
    /// Optional add-on for the frog mod. The laugh lives in the player's Idle_Variants PlayMaker template (frog_extras.py):
    /// NormalLoop waits (RandomWait) and then enters IdleFlourish_1, which plays Player_FrogLaugh and the FrogLaugh sound
    /// (AudioPlay on a temporary AudioSource). This add-on finds that sub-FSM on the player and
    /// <list type="bullet">
    /// <item>jumps to IdleFlourish_1 on a key or gamepad button while the frog is standing (the idle FSM is running);</item>
    /// <item>sets the idle wait, or turns the automatic laugh off;</item>
    /// <item>sets the laugh volume. The game plays its own audio through FMOD and nothing else uses Unity audio, so
    /// AudioListener.volume changes only the laugh.</item>
    /// </list>
    /// </summary>
    [BepInPlugin(Guid, "Frog Laugh", Version)]
    public sealed class Plugin : BasePlugin
    {
        public const string Guid = "com.riyelsinix.silverpines.froglaugh";
        public const string Version = "1.0.0";

        internal static ManualLogSource L;
        internal static ConfigEntry<KeyCode> Key;
        internal static ConfigEntry<string> PadButton;
        internal static ConfigEntry<string> PadHold;
        internal static ConfigEntry<float> Volume;
        internal static ConfigEntry<float> IdleSeconds;

        public override void Load()
        {
            L = Log;
            Key = Config.Bind("Trigger", "Key", KeyCode.F3, "Keyboard key that makes the frog laugh (while standing). None = off.");
            PadButton = Config.Bind("Trigger", "GamepadButton", "RightStickButton",
                                    "Gamepad button that makes the frog laugh: RightStickButton, LeftStickButton, " +
                                    "ButtonNorth, ButtonSouth, ButtonEast, ButtonWest, LeftShoulder, RightShoulder, " +
                                    "Select, Start, DpadUp, DpadDown, DpadLeft, DpadRight, or None.");
            PadHold = Config.Bind("Trigger", "GamepadHold", "None",
                                  "Optional button to hold together with GamepadButton (same names), e.g. LeftShoulder.");
            Volume = Config.Bind("Sound", "Volume", 0.8f,
                                 new ConfigDescription("Laugh volume, 0 = silent, 1 = loudest.", new AcceptableValueRange<float>(0f, 1f)));
            IdleSeconds = Config.Bind("Idle", "Seconds", 10f,
                                      "Seconds of standing still before the frog laughs on its own. 0 = never (only on the key).");
            ClassInjector.RegisterTypeInIl2Cpp<LaughDriver>();
            AddComponent<LaughDriver>();
            Log.LogInfo($"Frog Laugh {Version}: key {Key.Value}, gamepad {PadHold.Value}+{PadButton.Value}, " +
                        $"volume {Volume.Value:0.##}, idle {IdleSeconds.Value:0.#} s");
        }
    }

    public sealed class LaughDriver : MonoBehaviour
    {
        private const string LaughState = "IdleFlourish_1";
        private const string WaitState = "NormalLoop";
        private const float IntroSeconds = 0.67f;   // Player_StandingIdleStart, played before NormalLoop's wait

        private float _nextScan;
        private Fsm _idle;
        private bool _warned;

        public LaughDriver(IntPtr ptr) : base(ptr) { }

        private void Update()
        {
            try
            {
                Frame();
            }
            catch (Exception e)
            {
                if (!_warned)
                    Plugin.L.LogWarning($"Frog Laugh: {e.Message}");
                _warned = true;
            }
        }

        private void Frame()
        {
            AudioListener.volume = Mathf.Clamp01(Plugin.Volume.Value);
            var now = Time.realtimeSinceStartup;
            if (now >= _nextScan)
            {
                _nextScan = now + 0.5f;
                _idle = FindIdleFsm();
                if (_idle != null)
                    Configure(_idle);
            }
            if (!Pressed())
                return;
            var fsm = _idle ?? FindIdleFsm();
            if (fsm == null || !fsm.Active || !fsm.Started)
                return;   // walking, aiming, in a menu or a cutscene: the idle FSM is not running
            if (fsm.ActiveStateName == LaughState)
                return;
            Configure(fsm);
            fsm.SetState(LaughState);
        }

        [HideFromIl2Cpp]
        private static bool Pressed()
        {
            var key = Plugin.Key.Value;
            if (key != KeyCode.None && UnityInput.Current.GetKeyDown(key))
                return true;
            var pad = Gamepad.current;
            if (pad == null)
                return false;
            var button = Control(pad, Plugin.PadButton.Value);
            if (button == null || !button.wasPressedThisFrame)
                return false;
            var hold = Control(pad, Plugin.PadHold.Value);
            return hold == null || hold.isPressed;
        }

        [HideFromIl2Cpp]
        private static ButtonControl Control(Gamepad pad, string name) => (name ?? "").Trim().ToLowerInvariant() switch
        {
            "rightstickbutton" => pad.rightStickButton,
            "leftstickbutton" => pad.leftStickButton,
            "buttonnorth" => pad.buttonNorth,
            "buttonsouth" => pad.buttonSouth,
            "buttoneast" => pad.buttonEast,
            "buttonwest" => pad.buttonWest,
            "leftshoulder" => pad.leftShoulder,
            "rightshoulder" => pad.rightShoulder,
            "select" => pad.selectButton,
            "start" => pad.startButton,
            "dpadup" => pad.dpad.up,
            "dpaddown" => pad.dpad.down,
            "dpadleft" => pad.dpad.left,
            "dpadright" => pad.dpad.right,
            _ => null,
        };

        /// <summary>The Idle_Variants sub-FSM run by one of the player's PlayMaker FSMs, or null.</summary>
        [HideFromIl2Cpp]
        private static Fsm FindIdleFsm()
        {
            // GlobalReferences.Instance loads its asset synchronously when it is not loaded yet: never trigger that
            if (!GlobalReferences.Loaded)
                return null;
            var player = GlobalReferences.Instance.Anchors?.Gameplay?.PlayerAnchor?.Item;
            if (player == null || !player.activeInHierarchy)
                return null;
            foreach (var component in player.GetComponentsInChildren(Il2CppType.Of<PlayMakerFSM>(), true))
            {
                var found = Search(component?.TryCast<PlayMakerFSM>()?.Fsm, 0);
                if (found != null)
                    return found;
            }
            return null;
        }

        [HideFromIl2Cpp]
        private static Fsm Search(Fsm fsm, int depth)
        {
            if (fsm == null || depth > 4)
                return null;
            if (State(fsm, LaughState) != null && State(fsm, WaitState) != null)
                return fsm;
            var subs = fsm.SubFsmList;
            if (subs == null)
                return null;
            for (var i = 0; i < subs.Count; i++)
            {
                var found = Search(subs[i], depth + 1);
                if (found != null)
                    return found;
            }
            return null;
        }

        [HideFromIl2Cpp]
        private static FsmState State(Fsm fsm, string name)
        {
            var states = fsm.States;
            if (states == null)
                return null;
            foreach (var state in states)
                if (state != null && state.Name == name)
                    return state;
            return null;
        }

        /// <summary>Idle wait and sound level on this FSM instance (its actions are its own copies).</summary>
        [HideFromIl2Cpp]
        private static void Configure(Fsm fsm)
        {
            var seconds = Plugin.IdleSeconds.Value;
            var wait = seconds <= 0f ? 1e6f : Math.Max(0.1f, seconds - IntroSeconds);
            var waitState = State(fsm, WaitState);
            if (waitState?.Actions != null)
                foreach (var action in waitState.Actions)
                {
                    var random = action?.TryCast<RandomWait>();
                    if (random == null)
                        continue;
                    if (random.min != null)
                        random.min.Value = wait;
                    if (random.max != null)
                        random.max.Value = wait;
                }
            var laughState = State(fsm, LaughState);
            if (laughState?.Actions != null)
                foreach (var action in laughState.Actions)
                {
                    var play = action?.TryCast<AudioPlay>();
                    if (play?.volume != null)
                        play.volume.Value = 1f;   // the level itself comes from AudioListener.volume
                }
        }
    }
}
