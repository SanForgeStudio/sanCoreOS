/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;

namespace sanCore.lang
{
    /// <summary>What +, ==, [ ] and the other operators do with each kind of value.</summary>
    public static class Operators
    {
        public static Value Apply(Op op, Value left, Value right, Vm vm)
        {
            switch (op)
            {
                case Op.Equal:
                    return Value.Of(left.Same(right));
                case Op.NotEqual:
                    return Value.Of(!left.Same(right));
                case Op.Add when left.Kind == Kind.Text || right.Kind == Kind.Text:
                    return Join(left.ToString(), right.ToString(), vm);
                case Op.Add when left.Kind == Kind.List && right.Kind == Kind.List:
                    return Join(left.List, right.List, vm);
            }

            if (left.Kind == Kind.Number && right.Kind == Kind.Number)
            {
                return OnNumbers(op, left.Number, right.Number);
            }

            if (left.Kind == Kind.Text && right.Kind == Kind.Text && op >= Op.Less && op <= Op.GreaterEqual)
            {
                return OnNumbers(op, string.CompareOrdinal(left.Text, right.Text), 0);
            }

            throw new ScriptError($"'{SymbolOf(op)}' does not work on a {left.TypeName} and a {right.TypeName}");
        }

        public static Value Item(Value from, Value key)
        {
            switch (from.Kind)
            {
                case Kind.Map:
                    return from.Map.TryGetValue(KeyOf(key), out Value value) ? value : Value.Nil;
                case Kind.List:
                    return from.List[Position(key, from.List.Count)];
                case Kind.Text:
                    return Value.Of(from.Text[Position(key, from.Text.Length)].ToString());
                default:
                    throw new ScriptError($"A {from.TypeName} has no items");
            }
        }

        public static void SetItem(Value target, Value key, Value value)
        {
            switch (target.Kind)
            {
                case Kind.Map:
                    target.Map[KeyOf(key)] = value;
                    Vm.CheckItemCount(target.Map.Count);
                    break;
                case Kind.List:
                    target.List[Position(key, target.List.Count)] = value;
                    break;
                default:
                    throw new ScriptError($"I cannot change an item of a {target.TypeName}");
            }
        }

        private static Value OnNumbers(Op op, double left, double right)
        {
            switch (op)
            {
                case Op.Add: return Value.Of(left + right);
                case Op.Subtract: return Value.Of(left - right);
                case Op.Multiply: return Value.Of(left * right);
                case Op.Less: return Value.Of(left < right);
                case Op.LessEqual: return Value.Of(left <= right);
                case Op.Greater: return Value.Of(left > right);
                case Op.GreaterEqual: return Value.Of(left >= right);
            }

            if (right == 0)
            {
                throw new ScriptError("I cannot divide by 0");
            }

            // The remainder takes the sign of the divisor, so x % 10 is always 0 to 9
            return Value.Of(op == Op.Divide ? left / right : left - right * Math.Floor(left / right));
        }

        private static Value Join(string left, string right, Vm vm)
        {
            if (left.Length + right.Length > Vm.MaxTextLength)
            {
                throw new ScriptError("This text is too long");
            }

            vm.Charge(left.Length + right.Length);
            return Value.Of(left + right);
        }

        private static Value Join(List<Value> left, List<Value> right, Vm vm)
        {
            int count = left.Count + right.Count;
            Vm.CheckItemCount(count);
            vm.Charge(count);
            List<Value> joined = new List<Value>(count);
            joined.AddRange(left);
            joined.AddRange(right);
            return Value.Of(joined);
        }

        private static string KeyOf(Value key)
            => key.Kind == Kind.Text ? key.Text : throw new ScriptError($"A map looks things up by text, but got a {key.TypeName}");

        private static int Position(Value key, int count)
        {
            if (key.Kind != Kind.Number)
            {
                throw new ScriptError($"I need a number to find an item, but got a {key.TypeName}");
            }

            if (key.Number != Math.Floor(key.Number))
            {
                throw new ScriptError($"I need a whole number to find an item, but got {key}");
            }

            if (key.Number < 0 || key.Number >= count)
            {
                throw new ScriptError(count == 0
                    ? "There are no items here"
                    : $"There is no item {key}. The items here are 0 to {count - 1}");
            }

            return (int)key.Number;
        }

        private static string SymbolOf(Op op) => op switch
        {
            Op.Add => "+",
            Op.Subtract => "-",
            Op.Multiply => "*",
            Op.Divide => "/",
            Op.Remainder => "%",
            Op.Less => "<",
            Op.LessEqual => "<=",
            Op.Greater => ">",
            _ => ">=",
        };
    }
}
