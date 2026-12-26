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
    public enum Kind : byte
    {
        Nil,
        Bool,
        Number,
        Text,
        List,
        Map,
        Function,
        Builtin,
    }

    /// <summary>An error in a program, with the line it is on.</summary>
    public sealed class ScriptError : Exception
    {
        public int Line { get; set; }

        public ScriptError(string message, int line = 0) : base(message)
        {
            Line = line;
        }
    }

    /// <summary>Any value a SanScript program can hold.</summary>
    public readonly struct Value
    {
        private const double LargestWholeNumber = 1e15;
        private const int MaxPrintDepth = 4;
        private const int MaxPrintLength = 4000;

        public readonly Kind Kind;
        private readonly double number;
        private readonly object reference;

        private Value(Kind kind, double number, object reference)
        {
            Kind = kind;
            this.number = number;
            this.reference = reference;
        }

        public static readonly Value Nil = default;

        public static Value Of(double value) => new Value(Kind.Number, value, null);
        public static Value Of(bool value) => new Value(Kind.Bool, value ? 1 : 0, null);
        public static Value Of(string value) => new Value(Kind.Text, 0, value);
        public static Value Of(List<Value> value) => new Value(Kind.List, 0, value);
        public static Value Of(Dictionary<string, Value> value) => new Value(Kind.Map, 0, value);
        public static Value Of(Function value) => new Value(Kind.Function, 0, value);
        public static Value Of(Builtin value) => new Value(Kind.Builtin, 0, value);

        public double Number => number;
        public string Text => (string)reference;
        public List<Value> List => (List<Value>)reference;
        public Dictionary<string, Value> Map => (Dictionary<string, Value>)reference;
        public Function Function => (Function)reference;
        public Builtin Builtin => (Builtin)reference;

        /// <summary>Only false and nil count as false.</summary>
        public bool IsTrue => Kind != Kind.Nil && (Kind != Kind.Bool || number != 0);

        public string TypeName => Kind switch
        {
            Kind.Nil => "nil",
            Kind.Bool => "bool",
            Kind.Number => "number",
            Kind.Text => "text",
            Kind.List => "list",
            Kind.Map => "map",
            _ => "function",
        };

        public bool Same(Value other)
        {
            if (Kind != other.Kind)
            {
                return false;
            }

            return Kind switch
            {
                Kind.Nil => true,
                Kind.Bool or Kind.Number => number == other.number,
                Kind.Text => Text == other.Text,
                _ => ReferenceEquals(reference, other.reference),
            };
        }

        public override string ToString()
        {
            switch (Kind)
            {
                case Kind.Nil:
                    return "nil";
                case Kind.Bool:
                    return number != 0 ? "true" : "false";
                case Kind.Number:
                    return Format(number);
                case Kind.Text:
                    return Text;
                default:
                    StringBuilder text = new StringBuilder();
                    Write(text, 0);
                    return text.ToString();
            }
        }

        // A list can contain itself, so both depth and length are limited
        private void Write(StringBuilder text, int depth)
        {
            if (text.Length > MaxPrintLength || depth > MaxPrintDepth)
            {
                text.Append("...");
                return;
            }

            switch (Kind)
            {
                case Kind.List:
                    text.Append('[');
                    for (int i = 0; i < List.Count && text.Length <= MaxPrintLength; i++)
                    {
                        text.Append(i > 0 ? ", " : "");
                        List[i].Write(text, depth + 1);
                    }

                    text.Append(']');
                    break;
                case Kind.Map:
                    text.Append('{');
                    bool first = true;
                    foreach (KeyValuePair<string, Value> pair in Map)
                    {
                        if (text.Length > MaxPrintLength)
                        {
                            break;
                        }

                        text.Append(first ? "" : ", ").Append(pair.Key).Append(": ");
                        pair.Value.Write(text, depth + 1);
                        first = false;
                    }

                    text.Append('}');
                    break;
                case Kind.Text:
                    text.Append('"').Append(Text).Append('"');
                    break;
                case Kind.Function:
                    text.Append("function ").Append(Function.Name);
                    break;
                case Kind.Builtin:
                    text.Append("function ").Append(Builtin.Name);
                    break;
                default:
                    text.Append(ToString());
                    break;
            }
        }

        private static string Format(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return "not a number";
            }

            if (value == Math.Floor(value) && Math.Abs(value) < LargestWholeNumber)
            {
                return ((long)value).ToString(CultureInfo.InvariantCulture);
            }

            // 15 digits hides the 0.30000000000000004 kind of noise
            return value.ToString("G15", CultureInfo.InvariantCulture);
        }
    }
}
