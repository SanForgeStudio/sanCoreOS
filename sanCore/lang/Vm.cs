/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace sanCore.lang
{
    public enum VmState
    {
        Idle,       // nothing to do until an event calls a function
        Running,
        Waiting,    // in wait()
        Input,      // in input(), until Answer
        Stopped,
    }

    /// <summary>
    /// Runs a compiled program a slice at a time. It never calls itself for the
    /// program's own calls and loops, so whatever a program does, control comes
    /// back to the desktop after a few milliseconds.
    /// </summary>
    public sealed class Vm
    {
        public const int MaxItems = 100_000;
        public const int MaxTextLength = 1_000_000;

        private const int MaxCallDepth = 5000;
        private const int MaxStack = 200_000;
        private const int CostBetweenChecks = 500;
        private const int CharactersPerCost = 16;

        private struct Frame
        {
            public Function Function;
            public int Next;
            public int Base;
        }

        private readonly Program program;
        private readonly long started = Stopwatch.GetTimestamp();
        private readonly List<Frame> callers = new List<Frame>();
        private Value[] stack = new Value[256];
        private int top; // the first free place on the stack
        private Frame frame;
        private int cost;
        private double waitUntil;

        public Vm(Program program, IScriptHost host)
        {
            this.program = program;
            Host = host;
            Begin(program.Main, ReadOnlySpan<Value>.Empty);
        }

        public IScriptHost Host { get; }
        public VmState State { get; private set; }
        public Random Random { get; } = new Random();
        public double Milliseconds => Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        /// <summary>Whether the program has a function with this name, to be called for an event.</summary>
        public bool Handles(string name) => FindFunction(name) != null;

        /// <summary>Starts one of the program's functions. Only works while <see cref="VmState.Idle"/>.</summary>
        public void CallEvent(string name, params Value[] arguments)
        {
            Function function = FindFunction(name);
            if (function == null || State != VmState.Idle)
            {
                return;
            }

            if (function.Parameters > arguments.Length)
            {
                State = VmState.Stopped;
                throw new ScriptError($"'{name}' is called with {arguments.Length} values, but asks for {function.Parameters}", function.Line);
            }

            Begin(function, arguments.AsSpan(0, function.Parameters));
        }

        /// <summary>Gives a program that is in input() the line it is waiting for.</summary>
        public void Answer(string line)
        {
            if (State == VmState.Input)
            {
                stack[top - 1] = Value.Of(line);
                State = VmState.Running;
            }
        }

        public void Stop() => State = VmState.Stopped;

        /// <summary>Lets go of everything a stopped program made, so its memory can be used again.</summary>
        public void Release()
        {
            Array.Clear(program.Globals);
            callers.Clear();
            stack = Array.Empty<Value>();
        }

        public void Wait(double milliseconds)
        {
            waitUntil = Milliseconds + milliseconds;
            State = VmState.Waiting;
        }

        public void AskInput(string prompt)
        {
            State = VmState.Input;
            Host.AskInput(prompt);
        }

        /// <summary>Counts large pieces of work as more than one step, so time and memory are checked in time.</summary>
        public void Charge(int characters) => cost += characters / CharactersPerCost;

        /// <summary>Runs for about this long, or until the program ends or has to wait. A mistake throws a <see cref="ScriptError"/>.</summary>
        public void Run(double sliceMs)
        {
            if (State == VmState.Waiting && Milliseconds >= waitUntil)
            {
                State = VmState.Running;
            }

            long sliceStart = Stopwatch.GetTimestamp();
            try
            {
                while (State == VmState.Running)
                {
                    if (++cost >= CostBetweenChecks)
                    {
                        cost = 0;
                        Host.CheckMemory();
                        if (Stopwatch.GetElapsedTime(sliceStart).TotalMilliseconds >= sliceMs)
                        {
                            return;
                        }
                    }

                    Step();
                }
            }
            catch (ScriptError error)
            {
                State = VmState.Stopped;
                if (error.Line == 0)
                {
                    error.Line = frame.Function.Code[frame.Next - 1].Line;
                }

                throw;
            }
            catch
            {
                State = VmState.Stopped;
                throw;
            }
        }

        private Function FindFunction(string name)
        {
            if (!program.GlobalSlots.TryGetValue(name, out int slot))
            {
                return null;
            }

            Value value = program.Globals[slot];
            return value.Kind == Kind.Function ? value.Function : null;
        }

        private void Begin(Function function, ReadOnlySpan<Value> arguments)
        {
            // A call finds its function just below its arguments, also this first one
            top = 0;
            Push(Value.Of(function));
            foreach (Value argument in arguments)
            {
                Push(argument);
            }

            frame = new Frame { Function = function, Base = 1 };
            State = VmState.Running;
        }

        private void Step()
        {
            Instruction now = frame.Function.Code[frame.Next++];
            switch (now.Op)
            {
                case Op.Constant:
                    Push(frame.Function.Constants[now.A]);
                    break;
                case Op.GetLocal:
                    Push(stack[frame.Base + now.A]);
                    break;
                case Op.SetLocal:
                    stack[frame.Base + now.A] = stack[top - 1];
                    break;
                case Op.GetGlobal:
                    Push(program.Globals[now.A]);
                    break;
                case Op.SetGlobal:
                    program.Globals[now.A] = stack[top - 1];
                    break;
                case Op.Pop:
                    Pop();
                    break;
                case Op.Negate:
                    Value negated = Pop();
                    if (negated.Kind != Kind.Number)
                    {
                        throw new ScriptError($"'-' needs a number, but got a {negated.TypeName}");
                    }

                    Push(Value.Of(-negated.Number));
                    break;
                case Op.Not:
                    Push(Value.Of(!Pop().IsTrue));
                    break;
                case Op.Jump:
                    frame.Next = now.A;
                    break;
                case Op.JumpIfFalse:
                    if (!Pop().IsTrue)
                    {
                        frame.Next = now.A;
                    }

                    break;
                case Op.JumpIfFalseKeep:
                    JumpOrPop(!stack[top - 1].IsTrue, now.A);
                    break;
                case Op.JumpIfTrueKeep:
                    JumpOrPop(stack[top - 1].IsTrue, now.A);
                    break;
                case Op.Call:
                    Call(now.A);
                    break;
                case Op.Return:
                    Return();
                    break;
                case Op.MakeList:
                    MakeList(now.A);
                    break;
                case Op.MakeMap:
                    MakeMap(now.A);
                    break;
                case Op.CopyTwo:
                    Push(stack[top - 2]);
                    Push(stack[top - 2]);
                    break;
                case Op.Index:
                    Value key = Pop();
                    Value from = Pop();
                    Push(Operators.Item(from, key));
                    break;
                case Op.SetIndex:
                    Value value = Pop();
                    Value place = Pop();
                    Value target = Pop();
                    Operators.SetItem(target, place, value);
                    Push(value);
                    break;
                case Op.CheckFor:
                    CheckFor();
                    break;
                case Op.CountNext:
                    CountNext(now);
                    break;
                case Op.EachNext:
                    EachNext(now);
                    break;
                default:
                    Value right = Pop();
                    Value left = Pop();
                    Push(Operators.Apply(now.Op, left, right, this));
                    break;
            }
        }

        private void JumpOrPop(bool jump, int target)
        {
            if (jump)
            {
                frame.Next = target;
            }
            else
            {
                Pop();
            }
        }

        private void Call(int count)
        {
            Value callee = stack[top - 1 - count];
            if (callee.Kind == Kind.Builtin)
            {
                Builtin builtin = callee.Builtin;
                Value result = builtin.Call(this, stack.AsSpan(top - count, count));
                Drop(count + 1);
                Push(result);
                return;
            }

            if (callee.Kind != Kind.Function)
            {
                throw new ScriptError($"Only a function can be called, and this is a {callee.TypeName}. Is it a variable with the name of a function?");
            }

            Function function = callee.Function;
            if (count != function.Parameters)
            {
                throw new ScriptError($"'{function.Name}' needs {Builtin.Count(function.Parameters)}, but got {count}");
            }

            if (callers.Count >= MaxCallDepth)
            {
                throw new ScriptError($"'{function.Name}' keeps calling itself without an end");
            }

            callers.Add(frame);
            frame = new Frame { Function = function, Base = top - count };
        }

        private void Return()
        {
            Value result = Pop();
            Drop(top - frame.Base + 1);
            if (callers.Count == 0)
            {
                State = VmState.Idle;
                return;
            }

            frame = callers[callers.Count - 1];
            callers.RemoveAt(callers.Count - 1);
            Push(result);
        }

        private void MakeList(int count)
        {
            CheckItemCount(count);
            List<Value> list = new List<Value>(count);
            for (int i = top - count; i < top; i++)
            {
                list.Add(stack[i]);
            }

            Drop(count);
            Push(Value.Of(list));
        }

        private void MakeMap(int count)
        {
            Dictionary<string, Value> map = new Dictionary<string, Value>();
            for (int i = top - 2 * count; i < top; i += 2)
            {
                map[stack[i].Text] = stack[i + 1];
            }

            Drop(2 * count);
            Push(Value.Of(map));
        }

        private void CheckFor()
        {
            for (int i = top - 3; i < top; i++)
            {
                if (stack[i].Kind != Kind.Number)
                {
                    throw new ScriptError($"'for' counts with numbers, but got a {stack[i].TypeName}");
                }
            }

            if (stack[top - 1].Number == 0)
            {
                throw new ScriptError("'step' cannot be 0, because the loop would never end");
            }
        }

        private void CountNext(Instruction now)
        {
            int slot = frame.Base + now.B;
            double current = stack[slot].Number;
            double limit = stack[slot + 1].Number;
            double step = stack[slot + 2].Number;
            if (step > 0 ? current <= limit : current >= limit)
            {
                stack[slot] = Value.Of(current + step);
                Push(Value.Of(current));
            }
            else
            {
                frame.Next = now.A;
            }
        }

        private void EachNext(Instruction now)
        {
            int slot = frame.Base + now.B;
            int index = (int)stack[slot + 1].Number;
            Value source = stack[slot];
            if (source.Kind == Kind.Map)
            {
                // A copy of the names, so the loop may change the map
                source = Builtins.Keys(source.Map);
                Charge(source.List.Count * CharactersPerCost);
                stack[slot] = source;
            }

            if (source.Kind != Kind.List && source.Kind != Kind.Text)
            {
                throw new ScriptError($"'for ... in' needs a list, a map or a text, but got a {source.TypeName}");
            }

            int count = source.Kind == Kind.List ? source.List.Count : source.Text.Length;
            if (index >= count)
            {
                frame.Next = now.A;
                return;
            }

            stack[slot + 1] = Value.Of((double)(index + 1));
            Push(source.Kind == Kind.List ? source.List[index] : Value.Of(source.Text[index].ToString()));
        }

        public static void CheckItemCount(int count)
        {
            if (count > MaxItems)
            {
                throw new ScriptError($"This holds more than {MaxItems} items");
            }
        }

        private void Push(Value value)
        {
            if (top == stack.Length)
            {
                if (top >= MaxStack)
                {
                    throw new ScriptError("This needs too much memory");
                }

                Array.Resize(ref stack, top * 2);
            }

            stack[top++] = value;
        }

        private Value Pop()
        {
            Value value = stack[--top];
            stack[top] = default; // so the memory behind it can be freed
            return value;
        }

        private void Drop(int count)
        {
            top -= count;
            Array.Clear(stack, top, count);
        }
    }
}
