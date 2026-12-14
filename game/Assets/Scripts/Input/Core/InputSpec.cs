using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.Input.Core
{
    /// <summary>一个动作的三套映射（UI/input_hints.json 的 actions[]）。</summary>
    public sealed class InputActionSpec
    {
        public string Action;
        public string Touch;
        public string Keyboard;
        public string Gamepad;
    }

    /// <summary>
    /// 输入规格（需求 5.1 / 5.5 / 5.6）：9 个动作 × 3 套映射、设备切换 200 ms、辅助项、触控目标、键位提示面板。
    /// 检出不一致只记录，不阻断；引擎侧用它的数值，不另写常量。
    /// </summary>
    public sealed class InputSpec
    {
        public readonly List<InputActionSpec> Actions = new List<InputActionSpec>();
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Conflicts = new List<string>();

        public double ReflectInUiMs = 200;
        public int TouchMinDp = 48;
        public int TouchRecommendedDp = 56;
        public bool GamepadVibration;
        public bool KeycapPanel;
        public int KeycapCrossFadeMs = 200;
        public readonly List<string> AssistOptions = new List<string>();
        public readonly List<string> SupportedGamepads = new List<string>();

        public static readonly string[] RequiredActions =
        {
            "转向", "油门", "刹车", "鸣笛", "回头看", "视角切换", "交互（买 / 换电 / 对话）", "手机（导航 / 消息）", "拍照"
        };

        public static readonly string[] RequiredAssists =
        {
            "自动巡航（定速）", "自动回正", "转向灵敏度三档", "镜头晃动强度三档", "重力感应转向（默认关闭）"
        };

        public static InputSpec Load(ConfigCatalog config)
        {
            InputSpec spec = new InputSpec();
            if (config == null)
            {
                spec.Errors.Add("配置为空");
                return spec;
            }

            ConfigDocument doc = Find(config, "input_hints");
            if (doc == null)
            {
                spec.Errors.Add("UI：缺 input_hints.json");
                return spec;
            }

            JsonValue actions = doc.Root["actions"];
            for (int i = 0; i < (actions == null ? 0 : actions.Count); i++)
            {
                JsonValue node = actions[i];
                InputActionSpec action = new InputActionSpec();
                action.Action = node.StringOr("action", null);
                action.Touch = node.StringOr("touch", null);
                action.Keyboard = node.StringOr("kb", null);
                action.Gamepad = node.StringOr("gamepad", null);
                if (string.IsNullOrEmpty(action.Action))
                {
                    spec.Errors.Add("input_hints：actions[" + i + "] 缺 action");
                    continue;
                }
                if (string.IsNullOrEmpty(action.Touch) || string.IsNullOrEmpty(action.Keyboard))
                    spec.Errors.Add("input_hints：" + action.Action + " 缺触屏或键鼠映射");
                // 拍照在手柄上没有映射（需求 5.1 表格为「—」），允许。
                if (string.IsNullOrEmpty(action.Gamepad) && action.Action != "拍照")
                    spec.Errors.Add("input_hints：" + action.Action + " 缺手柄映射");
                spec.Actions.Add(action);
            }

            JsonValue device = doc.Root["deviceSwitch"];
            if (device != null) spec.ReflectInUiMs = device.NumberOr("reflectInUiMs", spec.ReflectInUiMs);

            JsonValue touch = doc.Root["touchTargets"];
            if (touch != null)
            {
                spec.TouchMinDp = (int)touch.NumberOr("minDp", spec.TouchMinDp);
                spec.TouchRecommendedDp = (int)touch.NumberOr("recommendedDp", spec.TouchRecommendedDp);
            }

            JsonValue gamepad = doc.Root["gamepad"];
            if (gamepad != null)
            {
                spec.GamepadVibration = gamepad["vibration"] != null && gamepad["vibration"].Kind == JsonKind.Bool
                    && gamepad["vibration"].BoolValue;
                spec.KeycapPanel = gamepad["keycapPanel"] != null && gamepad["keycapPanel"].Kind == JsonKind.Bool
                    && gamepad["keycapPanel"].BoolValue;
                JsonValue supported = gamepad["supported"];
                for (int i = 0; i < (supported == null ? 0 : supported.Count); i++)
                    spec.SupportedGamepads.Add(supported[i].StringValue);
            }

            JsonValue assist = doc.Root["assistOptions"];
            for (int i = 0; i < (assist == null ? 0 : assist.Count); i++) spec.AssistOptions.Add(assist[i].StringValue);

            JsonValue keycap = doc.Root["keycapPanel"];
            if (keycap != null) spec.KeycapCrossFadeMs = (int)keycap.NumberOr("crossFadeMs", spec.KeycapCrossFadeMs);

            spec.Check();
            return spec;
        }

        private static ConfigDocument Find(ConfigCatalog config, string id)
        {
            IReadOnlyList<ConfigDocument> docs = config.Documents;
            for (int i = 0; i < docs.Count; i++)
            {
                if (docs[i].Id == id) return docs[i];
            }
            return null;
        }

        public InputActionSpec Action(string name)
        {
            for (int i = 0; i < Actions.Count; i++) if (Actions[i].Action == name) return Actions[i];
            return null;
        }

        private void Check()
        {
            if (Actions.Count != RequiredActions.Length)
                Conflicts.Add("动作数 " + Actions.Count + "，需求 5.1 为 " + RequiredActions.Length);
            for (int i = 0; i < RequiredActions.Length; i++)
            {
                if (Action(RequiredActions[i]) == null) Conflicts.Add("缺动作「" + RequiredActions[i] + "」");
            }
            if (Math.Abs(ReflectInUiMs - 200) > 1e-9)
                Conflicts.Add("设备切换反映时间 " + ReflectInUiMs + " ms，需求 5.5 为 200 ms");
            if (TouchMinDp < 48) Conflicts.Add("触控最小目标 " + TouchMinDp + " dp 低于红线 48");
            if (TouchRecommendedDp < 56) Conflicts.Add("触控推荐目标 " + TouchRecommendedDp + " dp 低于 56");
            for (int i = 0; i < RequiredAssists.Length; i++)
            {
                if (!AssistOptions.Contains(RequiredAssists[i])) Conflicts.Add("缺辅助项「" + RequiredAssists[i] + "」");
            }
            if (KeycapPanel && KeycapCrossFadeMs > 200)
                Conflicts.Add("键位提示交叉淡入 " + KeycapCrossFadeMs + " ms 超过 200 ms");
        }
    }
}