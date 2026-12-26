/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace sanCore.lang
{
    public delegate Value BuiltinBody(Vm vm, Arguments arguments);

    public sealed class Builtin
    {
        public readonly string Name;
        private readonly int least;
        private readonly int most;
        private readonly BuiltinBody body;

        public Builtin(string name, int least, int most, BuiltinBody body)
        {
            Name = name;
            this.least = least;
            this.most = most;
            this.body = body;
        }

        public Value Call(Vm vm, ReadOnlySpan<Value> values)
        {
            if (values.Length < least || values.Length > most)
            {
                string needs = least == most ? Count(least) : $"{least} to {most} values";
                throw new ScriptError($"'{Name}' needs {needs}, but got {values.Length}");
            }

            return body(vm, new Arguments(Name, values));
        }

        public static string Count(int count) => count == 1 ? "1 value" : count + " values";
    }

    /// <summary>The values handed to a built-in function, read with a check on their kind.</summary>
    public readonly ref struct Arguments
    {
        private readonly string name;
        private readonly ReadOnlySpan<Value> values;

        public Arguments(string name, ReadOnlySpan<Value> values)
        {
            this.name = name;
            this.values = values;
        }

        public int Count => values.Length;
        public Value this[int index] => values[index];

        public double Number(int index) => Expect(index, Kind.Number).Number;
        public string Text(int index) => Expect(index, Kind.Text).Text;
        public List<Value> List(int index) => Expect(index, Kind.List).List;
        public Dictionary<string, Value> Map(int index) => Expect(index, Kind.Map).Map;

        /// <summary>A whole number, held between two limits.</summary>
        public int Whole(int index, int least, int most)
        {
            double number = Number(index);
            return double.IsNaN(number) ? least : (int)Math.Clamp(Math.Round(number), least, most);
        }

        public ScriptError Wrong(int index, string wanted)
            => new ScriptError($"'{name}' needs {wanted} as value {index + 1}, but got a {values[index].TypeName}");

        private Value Expect(int index, Kind kind)
        {
            Value value = values[index];
            if (value.Kind != kind)
            {
                string wanted = kind switch
                {
                    Kind.Number => "a number",
                    Kind.Text => "a text",
                    Kind.List => "a list",
                    _ => "a map",
                };
                throw Wrong(index, wanted);
            }

            return value;
        }
    }

    /// <summary>All functions the language comes with.</summary>
    public static class Builtins
    {
        private const int MaxCoordinate = 4096;
        private const int MinWindowWidth = 120;
        private const int MinWindowHeight = 60;
        private const int MaxDecimals = 10;
        private const int MinTextSize = 8;
        private const int MaxTextSize = 72;
        private const int NormalTextSize = 15;
        private const double MaxWaitMs = 24 * 60 * 60 * 1000.0;

        private static readonly Dictionary<string, int> colors = new Dictionary<string, int>
        {
            { "black", 0x000000 }, { "white", 0xFFFFFF }, { "gray", 0x808080 }, { "red", 0xDC3C46 },
            { "green", 0x54C478 }, { "blue", 0x4682E6 }, { "yellow", 0xF0C850 }, { "orange", 0xF08C32 },
            { "purple", 0x9650DC }, { "pink", 0xF078B4 }, { "cyan", 0x50C8DC }, { "brown", 0x8C5A32 },
        };

        // After the colors: static fields are set in this order
        public static readonly Dictionary<string, Builtin> All = Create();

        public static Value Keys(Dictionary<string, Value> map)
        {
            List<Value> keys = new List<Value>(map.Count);
            foreach (string key in map.Keys)
            {
                keys.Add(Value.Of(key));
            }

            return Value.Of(keys);
        }

        private static Dictionary<string, Builtin> Create()
        {
            Dictionary<string, Builtin> all = new Dictionary<string, Builtin>();
            void Add(string name, int least, int most, BuiltinBody body) => all.Add(name, new Builtin(name, least, most, body));

            AddProgram(Add);
            AddNumbers(Add);
            AddTexts(Add);
            AddLists(Add);
            AddWindow(Add);
            return all;
        }

        private delegate void Adder(string name, int least, int most, BuiltinBody body);

        private static void AddProgram(Adder add)
        {
            add("print", 0, 20, (vm, a) =>
            {
                StringBuilder line = new StringBuilder();
                for (int i = 0; i < a.Count; i++)
                {
                    line.Append(i > 0 ? " " : "").Append(a[i].ToString());
                }

                vm.Charge(line.Length);
                vm.Host.Print(line.ToString());
                return Value.Nil;
            });
            add("input", 0, 1, (vm, a) =>
            {
                vm.AskInput(a.Count > 0 ? a[0].ToString() : "");
                return Value.Nil; // replaced by the answer
            });
            add("wait", 1, 1, (vm, a) =>
            {
                vm.Wait(Math.Clamp(a.Number(0), 0, MaxWaitMs));
                return Value.Nil;
            });
            add("stop", 0, 0, (vm, a) =>
            {
                vm.Stop();
                return Value.Nil;
            });
            add("time", 0, 0, (vm, a) => Value.Of(Math.Floor(vm.Milliseconds)));
            add("now", 0, 0, (vm, a) =>
            {
                DateTime now = DateTime.Now;
                return Value.Of(new Dictionary<string, Value>
                {
                    { "year", Value.Of((double)now.Year) },
                    { "month", Value.Of((double)now.Month) },
                    { "day", Value.Of((double)now.Day) },
                    { "hour", Value.Of((double)now.Hour) },
                    { "minute", Value.Of((double)now.Minute) },
                    { "second", Value.Of((double)now.Second) },
                });
            });
            add("type", 1, 1, (vm, a) => Value.Of(a[0].TypeName));
            add("readfile", 1, 1, (vm, a) =>
            {
                string text = vm.Host.ReadFile(a.Text(0));
                return text == null ? Value.Nil : Value.Of(text);
            });
            add("writefile", 2, 2, (vm, a) =>
            {
                vm.Host.WriteFile(a.Text(0), a[1].ToString());
                return Value.Nil;
            });
        }

        private static void AddNumbers(Adder add)
        {
            add("num", 1, 1, (vm, a) => a[0].Kind switch
            {
                Kind.Number => a[0],
                Kind.Text => ParseNumber(a[0].Text),
                _ => Value.Nil,
            });
            add("round", 1, 2, (vm, a) =>
            {
                double scale = Math.Pow(10, a.Count > 1 ? a.Whole(1, 0, MaxDecimals) : 0);
                return Value.Of(Math.Round(a.Number(0) * scale, MidpointRounding.AwayFromZero) / scale);
            });
            add("floor", 1, 1, (vm, a) => Value.Of(Math.Floor(a.Number(0))));
            add("abs", 1, 1, (vm, a) => Value.Of(Math.Abs(a.Number(0))));
            add("sin", 1, 1, (vm, a) => Value.Of(Math.Sin(a.Number(0))));
            add("cos", 1, 1, (vm, a) => Value.Of(Math.Cos(a.Number(0))));
            add("pow", 2, 2, (vm, a) => Value.Of(Math.Pow(a.Number(0), a.Number(1))));
            add("sqrt", 1, 1, (vm, a) => a.Number(0) >= 0
                ? Value.Of(Math.Sqrt(a.Number(0)))
                : throw new ScriptError("'sqrt' does not work on a number below 0"));
            add("min", 2, 2, (vm, a) => Value.Of(Math.Min(a.Number(0), a.Number(1))));
            add("max", 2, 2, (vm, a) => Value.Of(Math.Max(a.Number(0), a.Number(1))));
            add("random", 2, 2, (vm, a) =>
            {
                double least = Math.Ceiling(Math.Min(a.Number(0), a.Number(1)));
                double most = Math.Floor(Math.Max(a.Number(0), a.Number(1)));
                return Value.Of(Math.Min(most, least + Math.Floor(vm.Random.NextDouble() * (most - least + 1))));
            });
        }

        private static void AddTexts(Adder add)
        {
            add("str", 1, 1, (vm, a) => Value.Of(a[0].ToString()));
            add("upper", 1, 1, (vm, a) => Value.Of(Charged(vm, a.Text(0)).ToUpperInvariant()));
            add("lower", 1, 1, (vm, a) => Value.Of(Charged(vm, a.Text(0)).ToLowerInvariant()));
            add("trim", 1, 1, (vm, a) => Value.Of(Charged(vm, a.Text(0)).Trim()));
            add("sub", 2, 3, (vm, a) =>
            {
                string text = Charged(vm, a.Text(0));
                int start = a.Whole(1, 0, text.Length);
                int length = a.Count > 2 ? a.Whole(2, 0, text.Length - start) : text.Length - start;
                return Value.Of(text.Substring(start, length));
            });
            add("replace", 3, 3, (vm, a) => Replace(vm, a.Text(0), a.Text(1), a.Text(2)));
            add("split", 2, 2, (vm, a) => Split(vm, a.Text(0), a.Text(1)));
            add("join", 2, 2, (vm, a) => Join(vm, a.List(0), a.Text(1)));
            add("find", 2, 2, (vm, a) =>
            {
                if (a[0].Kind == Kind.Text)
                {
                    return Value.Of((double)Charged(vm, a[0].Text).IndexOf(a.Text(1), StringComparison.Ordinal));
                }

                List<Value> list = a[0].Kind == Kind.List ? a[0].List : throw a.Wrong(0, "a list or a text");
                Value wanted = a[1];
                vm.Charge(list.Count);
                return Value.Of((double)list.FindIndex(item => item.Same(wanted)));
            });
        }

        private static void AddLists(Adder add)
        {
            add("len", 1, 1, (vm, a) => a[0].Kind switch
            {
                Kind.Text => Value.Of((double)a[0].Text.Length),
                Kind.List => Value.Of((double)a[0].List.Count),
                Kind.Map => Value.Of((double)a[0].Map.Count),
                _ => throw a.Wrong(0, "a list, a map or a text"),
            });
            add("push", 2, 2, (vm, a) =>
            {
                List<Value> list = a.List(0);
                Vm.CheckItemCount(list.Count + 1);
                list.Add(a[1]);
                return Value.Nil;
            });
            add("pop", 1, 1, (vm, a) =>
            {
                List<Value> list = a.List(0);
                if (list.Count == 0)
                {
                    return Value.Nil;
                }

                Value last = list[list.Count - 1];
                list.RemoveAt(list.Count - 1);
                return last;
            });
            add("insert", 3, 3, (vm, a) =>
            {
                List<Value> list = a.List(0);
                Vm.CheckItemCount(list.Count + 1);
                vm.Charge(list.Count);
                list.Insert(a.Whole(1, 0, list.Count), a[2]);
                return Value.Nil;
            });
            add("remove", 2, 2, (vm, a) =>
            {
                Value item;
                if (a[0].Kind == Kind.Map)
                {
                    item = a[0].Map.TryGetValue(a.Text(1), out Value found) ? found : Value.Nil;
                    a[0].Map.Remove(a.Text(1));
                    return item;
                }

                List<Value> list = a[0].Kind == Kind.List ? a[0].List : throw a.Wrong(0, "a list or a map");
                item = Operators.Item(a[0], a[1]);
                vm.Charge(list.Count);
                list.RemoveAt((int)a.Number(1));
                return item;
            });
            add("sort", 1, 1, (vm, a) => Sort(vm, a.List(0)));
            add("keys", 1, 1, (vm, a) =>
            {
                vm.Charge(a.Map(0).Count * 16);
                return Keys(a.Map(0));
            });
            add("has", 2, 2, (vm, a) => Value.Of(a.Map(0).ContainsKey(a.Text(1))));
        }

        private static void AddWindow(Adder add)
        {
            add("window", 3, 3, (vm, a) =>
            {
                vm.Host.OpenWindow(a.Text(0), a.Whole(1, MinWindowWidth, MaxCoordinate), a.Whole(2, MinWindowHeight, MaxCoordinate));
                return Value.Nil;
            });
            add("width", 0, 0, (vm, a) => Value.Of((double)Screen(vm).Width));
            add("height", 0, 0, (vm, a) => Value.Of((double)Screen(vm).Height));
            add("mousex", 0, 0, (vm, a) => Value.Of((double)Screen(vm).MouseX));
            add("mousey", 0, 0, (vm, a) => Value.Of((double)Screen(vm).MouseY));
            add("mousedown", 0, 0, (vm, a) => Value.Of(Screen(vm).MouseDown));
            add("rgb", 3, 3, (vm, a) => Value.Of((double)((a.Whole(0, 0, 255) << 16) | (a.Whole(1, 0, 255) << 8) | a.Whole(2, 0, 255))));
            add("clear", 0, 1, (vm, a) =>
            {
                Screen(vm).Clear(a.Count > 0 ? ColorOf(a, 0) : 0);
                vm.Charge(Screen(vm).Width * Screen(vm).Height / 4);
                return Value.Nil;
            });
            add("rect", 5, 5, (vm, a) =>
            {
                int width = a.Whole(2, 0, MaxCoordinate);
                int height = a.Whole(3, 0, MaxCoordinate);
                Screen(vm).Rectangle(Place(a, 0), Place(a, 1), width, height, ColorOf(a, 4));
                ChargePixels(vm, width, height);
                return Value.Nil;
            });
            add("circle", 4, 4, (vm, a) =>
            {
                int radius = a.Whole(2, 0, MaxCoordinate);
                Screen(vm).Circle(Place(a, 0), Place(a, 1), radius, ColorOf(a, 3));
                ChargePixels(vm, 2 * radius, 2 * radius);
                return Value.Nil;
            });
            add("line", 5, 5, (vm, a) =>
            {
                Screen(vm).Line(Place(a, 0), Place(a, 1), Place(a, 2), Place(a, 3), ColorOf(a, 4));
                ChargePixels(vm, MaxCoordinate, 1);
                return Value.Nil;
            });
            add("text", 3, 5, (vm, a) =>
            {
                string text = a[0].ToString();
                int color = a.Count > 3 ? ColorOf(a, 3) : colors["white"];
                int size = a.Count > 4 ? a.Whole(4, MinTextSize, MaxTextSize) : NormalTextSize;
                Screen(vm).Text(text, Place(a, 1), Place(a, 2), color, size);
                ChargePixels(vm, Math.Min(text.Length, MaxCoordinate) * size, size);
                return Value.Nil;
            });
            add("button", 5, 5, (vm, a) =>
            {
                int width = a.Whole(3, 0, MaxCoordinate);
                int height = a.Whole(4, 0, MaxCoordinate);
                Screen(vm).Button(a[0].ToString(), Place(a, 1), Place(a, 2), width, height);
                ChargePixels(vm, width, height);
                return Value.Nil;
            });
            add("inside", 6, 6, (vm, a) =>
            {
                double x = a.Number(0) - a.Number(2);
                double y = a.Number(1) - a.Number(3);
                return Value.Of(x >= 0 && y >= 0 && x < a.Number(4) && y < a.Number(5));
            });
        }

        // ---- Helpers ----

        private static IScriptScreen Screen(Vm vm)
            => vm.Host.Screen ?? throw new ScriptError("Open a window first, for example: window(\"My app\", 400, 300)");

        private static int Place(Arguments a, int index) => a.Whole(index, -MaxCoordinate, MaxCoordinate);

        private static void ChargePixels(Vm vm, int width, int height)
            => vm.Charge(Math.Min(width, Screen(vm).Width) * Math.Min(height, Screen(vm).Height) / 4);

        private static int ColorOf(Arguments a, int index)
        {
            Value value = a[index];
            if (value.Kind == Kind.Number)
            {
                return a.Whole(index, 0, 0xFFFFFF);
            }

            string name = value.Kind == Kind.Text ? value.Text : throw a.Wrong(index, "a color");
            if (colors.TryGetValue(name, out int color))
            {
                return color;
            }

            if (name.Length == 7 && name[0] == '#' && int.TryParse(name.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out color))
            {
                return color;
            }

            throw new ScriptError($"I don't know the color \"{name}\". Use a name like \"red\", or \"#ff8800\", or rgb(255, 136, 0)");
        }

        private static Value ParseNumber(string text)
        {
            const NumberStyles Style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
            return double.TryParse(text, Style, CultureInfo.InvariantCulture, out double number) ? Value.Of(number) : Value.Nil;
        }

        private static string Charged(Vm vm, string text)
        {
            vm.Charge(text.Length);
            return text;
        }

        private static Value Replace(Vm vm, string text, string from, string to)
        {
            if (from == "")
            {
                throw new ScriptError("'replace' needs something to look for");
            }

            // Checked before it is built, because the result can be far larger than the text
            long length = text.Length;
            for (int at = text.IndexOf(from, StringComparison.Ordinal); at >= 0; at = text.IndexOf(from, at + from.Length, StringComparison.Ordinal))
            {
                length += to.Length - from.Length;
            }

            CheckLength(length);
            vm.Charge(text.Length + (int)length);
            return Value.Of(text.Replace(from, to, StringComparison.Ordinal));
        }

        private static Value Split(Vm vm, string text, string separator)
        {
            List<Value> parts = new List<Value>();
            int start = 0;
            while (start <= text.Length)
            {
                int end;
                if (separator == "")
                {
                    end = start + 1; // every character on its own
                    if (start == text.Length)
                    {
                        break;
                    }
                }
                else
                {
                    end = text.IndexOf(separator, start, StringComparison.Ordinal);
                    end = end < 0 ? text.Length : end;
                }

                Vm.CheckItemCount(parts.Count + 1);
                parts.Add(Value.Of(text.Substring(start, end - start)));
                start = separator == "" ? end : end + separator.Length;
            }

            vm.Charge(text.Length + parts.Count * 16);
            return Value.Of(parts);
        }

        private static Value Join(Vm vm, List<Value> list, string separator)
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                text.Append(i > 0 ? separator : "").Append(list[i].ToString());
                CheckLength(text.Length);
            }

            vm.Charge(text.Length + list.Count * 16);
            return Value.Of(text.ToString());
        }

        private static Value Sort(Vm vm, List<Value> list)
        {
            foreach (Value item in list)
            {
                if (item.Kind != list[0].Kind || (item.Kind != Kind.Number && item.Kind != Kind.Text))
                {
                    throw new ScriptError("'sort' needs a list with only numbers or only texts");
                }
            }

            vm.Charge(list.Count * 64);
            List<Value> sorted = new List<Value>(list);
            sorted.Sort((x, y) => x.Kind == Kind.Number ? x.Number.CompareTo(y.Number) : string.CompareOrdinal(x.Text, y.Text));
            return Value.Of(sorted);
        }

        private static void CheckLength(long length)
        {
            if (length > Vm.MaxTextLength)
            {
                throw new ScriptError("This text is too long");
            }
        }
    }
}
