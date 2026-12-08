using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Gta6LaptopLauncher
{
    internal static class KeyboardBindings
    {
        internal sealed class Binding
        {
            internal readonly string Name, Label, Category, DefaultValue;
            internal readonly string[] Aliases;
            internal Binding(string name, string label, string category, string defaultValue, params string[] aliases)
            {
                Name = name;
                Label = label;
                Category = category;
                DefaultValue = defaultValue;
                Aliases = aliases;
            }
        }

        private const string Movement = "移动与动作";
        private const string Menus = "菜单与方向键";
        private const string Vehicles = "驾驶与特殊操作";
        private const string Flight = "飞行";
        private static readonly Binding[] Actions =
        {
            new Binding("move_up", "前进", Movement, "W", "moveup"),
            new Binding("move_down", "后退", Movement, "S", "movedown"),
            new Binding("move_left", "向左移动", Movement, "A", "moveleft"),
            new Binding("move_right", "向右移动", Movement, "D", "moveright"),
            new Binding("sprint", "冲刺", Movement, "Shift", "a"),
            new Binding("jump", "跳跃", Movement, "Space", "x"),
            new Binding("crouch", "蹲下", Movement, "Ctrl", "ls"),
            new Binding("walk", "慢走", Movement, "none"),
            new Binding("interact", "互动", Movement, "E"),
            new Binding("enter_vehicle", "上车 / 下车", Movement, "F", "y"),
            new Binding("weapon_wheel", "武器轮盘", Movement, "Tab", "lb"),
            new Binding("aim_key", "瞄准备用键", Movement, "Z", "lt"),
            new Binding("shoot_key", "开火备用键", Movement, "X", "rt"),
            new Binding("reload", "换弹", Movement, "R", "b"),
            new Binding("melee", "近战备用键", Movement, "none"),
            new Binding("cover", "掩护", Movement, "Q", "rb"),
            new Binding("look_behind", "向后看", Movement, "C", "rs"),
            new Binding("focus", "专注 / 特殊动作", Movement, "CapsLock"),
            new Binding("confirm", "确认", Menus, "Enter"),
            new Binding("cancel", "返回", Menus, "Backspace"),
            new Binding("menu", "打开菜单", Menus, "Esc", "start"),
            new Binding("pause", "暂停备用键", Menus, "P"),
            new Binding("map", "地图快捷键", Menus, "M"),
            new Binding("view", "切换视角", Menus, "V", "back", "select"),
            new Binding("dpad_up", "方向上 / 手机", Menus, "Up", "dpadup"),
            new Binding("dpad_down", "方向下", Menus, "Down", "dpaddown"),
            new Binding("dpad_left", "方向左", Menus, "Left", "dpadleft"),
            new Binding("dpad_right", "方向右", Menus, "Right", "dpadright"),
            new Binding("handbrake", "手刹", Vehicles, "Space"),
            new Binding("horn", "喇叭", Vehicles, "none"),
            new Binding("radio_wheel", "电台 / 车辆菜单", Vehicles, "none"),
            new Binding("headlights", "车灯", Vehicles, "none"),
            new Binding("right_stick_mouse", "鼠标控制右摇杆", Vehicles, "Alt", "rightstickmouse"),
            new Binding("left_stick_drag", "解谜时拖动左摇杆", Vehicles, "none"),
            new Binding("right_stick_drag", "解谜时拖动右摇杆", Vehicles, "none"),
            new Binding("flight_throttle_up", "加油 / 上升", Flight, "none", "flightthrottleup"),
            new Binding("flight_throttle_down", "减速 / 下降", Flight, "none", "flightthrottledown"),
            new Binding("flight_yaw_left", "左偏航", Flight, "none", "flightyawleft"),
            new Binding("flight_yaw_right", "右偏航", Flight, "none", "flightyawright"),
            new Binding("flight_pitch_down", "机头向下", Flight, "none", "flightpitchdown"),
            new Binding("flight_pitch_up", "机头向上", Flight, "none", "flightpitchup"),
            new Binding("flight_roll_left", "向左横滚", Flight, "none", "flightrollleft"),
            new Binding("flight_roll_right", "向右横滚", Flight, "none", "flightrollright"),
            new Binding("flight_fire", "飞机武器", Flight, "none", "flightfire"),
            new Binding("flight_gear", "起落架", Flight, "none", "flightgear"),
        };
        private static readonly Regex Key = new Regex(
            @"\A(?:[A-Z0-9]|F(?:[1-9]|1[012])|Mouse[1-5]|Num(?:[0-9]|Add|Subtract|Multiply|Divide|Decimal)|Space|Shift|Ctrl|Alt|Enter|Esc|Tab|Backspace|CapsLock|Up|Down|Left|Right|Insert|Delete|Home|End|PageUp|PageDown|Minus|Equals|Comma|Period|Slash|Semicolon|LBracket|RBracket|Backslash|Grave|Quote|none)\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static string GetPath(string state) { return Path.Combine(state, "controls.ini"); }

        internal static void Ensure(string state)
        {
            if (!File.Exists(GetPath(state))) Write(state, new string[0]);
        }

        internal static object Read(string state)
        {
            var input = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in ReadLines(state))
            {
                var text = line.Split(';', '#')[0];
                var split = text.IndexOf('=');
                if (split < 1) continue;
                var key = text.Substring(0, split).Trim();
                var value = text.Substring(split + 1).Trim();
                if (key.Length > 0 && value.Length > 0) input[key] = value;
            }
            string driving;
            return new
            {
                driving = input.TryGetValue("keyboard_driving", out driving) &&
                    (driving == "1" || driving.Equals("true", StringComparison.OrdinalIgnoreCase) || driving.Equals("on", StringComparison.OrdinalIgnoreCase)),
                actions = Actions.Select(binding =>
                {
                    string selected;
                    var value = Lookup(binding, input, out selected) ? selected : binding.DefaultValue;
                    return new { name = binding.Name, label = binding.Label, category = binding.Category, value = value.Length <= 80 ? value : binding.DefaultValue };
                }).ToArray()
            };
        }

        private static bool Lookup(Binding binding, Dictionary<string, string> input, out string value)
        {
            // Most Larp aliases precede the documented names. Flight actions and menus check the canonical name first.
            var canonicalFirst = binding.Category == Flight || binding.Name == "menu" || binding.Name == "view";
            if (canonicalFirst && input.TryGetValue(binding.Name, out value)) return true;
            foreach (var alias in binding.Aliases)
                if (input.TryGetValue(alias, out value)) return true;
            return input.TryGetValue(binding.Name, out value);
        }

        internal static void Set(string state, string action, string key)
        {
            var binding = Actions.FirstOrDefault(item => item.Name == action);
            if (binding == null || key == null || (key.Length != 0 && !Key.IsMatch(key)))
                throw new InvalidDataException("无法识别这个键位。");
            var lines = ReadLines(state).Where(line => !Matches(line, binding.Name) &&
                !binding.Aliases.Any(alias => Matches(line, alias)) && !Matches(line, "profile")).ToList();
            lines.Add("profile = custom");
            lines.Add(binding.Name + " = " + (key.Length == 0 ? binding.DefaultValue : key));
            Write(state, lines);
        }

        internal static void SetDriving(string state, bool enabled)
        {
            var lines = ReadLines(state).Where(line => !Matches(line, "keyboard_driving")).ToList();
            lines.Add("keyboard_driving = " + (enabled ? "1" : "0"));
            Write(state, lines);
        }

        private static bool Matches(string line, string key)
        {
            var text = line.Split(';', '#')[0];
            var split = text.IndexOf('=');
            return split > 0 && text.Substring(0, split).Trim().Equals(key, StringComparison.OrdinalIgnoreCase);
        }

        private static string[] ReadLines(string state)
        {
            var path = GetPath(state);
            return File.Exists(path) ? File.ReadAllLines(path) : new string[0];
        }

        private static void Write(string state, IEnumerable<string> lines)
        {
            Directory.CreateDirectory(state);
            var path = GetPath(state);
            var staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(staging, lines, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(staging, path, null);
                else File.Move(staging, path);
            }
            finally
            {
                try { File.Delete(staging); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
