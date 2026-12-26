/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.Collections.Generic;

namespace sanCore.lang
{
    public enum Op : byte
    {
        Constant,
        GetLocal,
        SetLocal,
        GetGlobal,
        SetGlobal,
        Pop,
        Add,
        Subtract,
        Multiply,
        Divide,
        Remainder,
        Negate,
        Not,
        Equal,
        NotEqual,
        Less,
        LessEqual,
        Greater,
        GreaterEqual,
        Jump,
        JumpIfFalse,       // takes the condition off the stack
        JumpIfFalseKeep,   // leaves it there when jumping, for 'and'
        JumpIfTrueKeep,    // the same for 'or'
        Call,
        Return,
        MakeList,
        MakeMap,
        CopyTwo,           // the list and the place, for a += on an item
        Index,
        SetIndex,
        CheckFor,
        CountNext,
        EachNext,
    }

    public struct Instruction
    {
        public Op Op;
        public int A;
        public int B;
        public int Line;
    }

    public sealed class Function
    {
        public string Name;
        public int Line;
        public int Parameters;
        public readonly List<Instruction> Code = new List<Instruction>();
        public readonly List<Value> Constants = new List<Value>();
    }

    /// <summary>A compiled program: its main code, and its functions already placed in the globals.</summary>
    public sealed class Program
    {
        public Function Main;
        public Value[] Globals;
        public Dictionary<string, int> GlobalSlots;
    }

    /// <summary>
    /// Turns source text into instructions for <see cref="Vm"/>. Variables made
    /// outside any block are global; all others live until their block ends.
    /// </summary>
    public sealed class Compiler
    {
        private const int MaxNesting = 60;

        private sealed class Local
        {
            public string Name;
            public int Depth;
        }

        private sealed class Loop
        {
            public int LocalCount;
            public int ContinueLocalCount;
            public readonly List<int> Breaks = new List<int>();
            public readonly List<int> Continues = new List<int>();
        }

        private readonly List<Token> tokens;
        private readonly Dictionary<string, int> globals = new Dictionary<string, int>();
        private readonly Dictionary<string, int> undeclared = new Dictionary<string, int>(); // name to first line used
        private readonly List<Value> globalValues = new List<Value>();

        private int at;
        private int nesting;
        private Function function;
        private List<Local> locals = new List<Local>();
        private List<Loop> loops = new List<Loop>();
        private int depth;
        private int shortCircuitEnd = -1; // where the code of the last 'and' or 'or' ended
        private bool insideFunction;

        private Compiler(string source)
        {
            tokens = Lexer.Read(source);
        }

        public static Program Compile(string source) => new Compiler(source).CompileProgram();

        private Token Current => tokens[at];

        private Program CompileProgram()
        {
            Function main = new Function { Name = "main" };
            function = main;
            while (Current.Kind != TokenKind.End)
            {
                Statement();
            }

            EmitConstant(Value.Nil);
            Emit(Op.Return);

            foreach (KeyValuePair<string, int> name in undeclared)
            {
                throw new ScriptError($"I don't know '{name.Key}'. Make it first with: let {name.Key} = ...", name.Value);
            }

            return new Program { Main = main, Globals = globalValues.ToArray(), GlobalSlots = globals };
        }

        // ---- Statements ----

        private void Statement()
        {
            if (Current.Kind == TokenKind.NewLine)
            {
                at++;
                return;
            }

            if (Current.Kind == TokenKind.Keyword)
            {
                switch (Current.Text)
                {
                    case "let":
                        Let();
                        return;
                    case "func":
                        FunctionDeclaration();
                        return;
                    case "if":
                        If();
                        return;
                    case "while":
                        While();
                        return;
                    case "for":
                        For();
                        return;
                    case "return":
                        Return();
                        return;
                    case "break":
                    case "continue":
                        LeaveLoop();
                        return;
                    case "end":
                        throw Error("This 'end' closes nothing");
                    case "else":
                        throw Error("This 'else' has no 'if'");
                }
            }

            ExpressionStatement();
        }

        private void Let()
        {
            at++;
            string name = ExpectName("a name after 'let'");
            Expect("=");
            Expression();

            if (depth == 0 && !insideFunction)
            {
                int slot = GlobalSlot(name);
                if (globalValues[slot].Kind == Kind.Function)
                {
                    throw new ScriptError($"'{name}' is already a function. Pick another name", tokens[at - 1].Line);
                }

                undeclared.Remove(name);
                Emit(Op.SetGlobal, slot);
                Emit(Op.Pop);
            }
            else
            {
                // The value stays on the stack: that place is the variable
                AddLocal(name);
            }

            EndStatement();
        }

        private void FunctionDeclaration()
        {
            if (insideFunction || depth > 0)
            {
                throw Error("A function cannot be made inside another block");
            }

            int line = Current.Line;
            at++;
            string name = ExpectName("a name after 'func'");
            if (globals.ContainsKey(name) && !undeclared.ContainsKey(name))
            {
                throw Error($"'{name}' is made twice. Pick another name");
            }

            int slot = GlobalSlot(name);

            Function outer = function;
            shortCircuitEnd = -1;
            function = new Function { Name = name, Line = line };
            insideFunction = true;

            Expect("(");
            while (!Check(")"))
            {
                string parameter = ExpectName("a parameter name");
                AddLocal(parameter);
                function.Parameters++;
                if (!Accept(","))
                {
                    break;
                }
            }

            Expect(")");
            EndStatement();
            Block(line, "func");
            Accept("end");
            EmitConstant(Value.Nil);
            Emit(Op.Return);

            globalValues[slot] = Value.Of(function);
            undeclared.Remove(name);
            function = outer;
            insideFunction = false;
            shortCircuitEnd = -1;
            locals.Clear();
            EndStatement();
        }

        private void If()
        {
            int line = Current.Line;
            List<int> ends = new List<int>();
            while (true)
            {
                at++; // 'if'
                Expression();
                EndStatement();
                int skip = Emit(Op.JumpIfFalse);
                Block(line, "if", "else");
                ends.Add(Emit(Op.Jump));
                Patch(skip);

                if (!Accept("else"))
                {
                    break;
                }

                if (!Check("if"))
                {
                    EndStatement();
                    Block(line, "if");
                    break;
                }
            }

            Expect("end");
            EndStatement();
            foreach (int jump in ends)
            {
                Patch(jump);
            }
        }

        private void While()
        {
            int line = Current.Line;
            at++;
            int start = function.Code.Count;
            Expression();
            EndStatement();
            int exit = Emit(Op.JumpIfFalse);

            Loop loop = BeginLoop();
            Block(line, "while");
            Expect("end");
            EndStatement();
            PatchAll(loop.Continues);
            Emit(Op.Jump, start);
            Patch(exit);
            EndLoop(loop);
        }

        private void For()
        {
            int line = Current.Line;
            at++;
            string name = ExpectName("a name after 'for'");
            depth++;

            // Two hidden variables keep the loop's state, so the body cannot disturb it
            bool counting = Accept("=");
            Op next;
            if (counting)
            {
                Expression();
                Expect("to");
                Expression();
                if (Accept("step"))
                {
                    Expression();
                }
                else
                {
                    EmitConstant(Value.Of(1.0));
                }

                AddLocal(null);
                AddLocal(null);
                AddLocal(null);
                Emit(Op.CheckFor);
                next = Op.CountNext;
            }
            else
            {
                Expect("in");
                Expression();
                EmitConstant(Value.Of(0.0));
                AddLocal(null);
                AddLocal(null);
                next = Op.EachNext;
            }

            EndStatement();
            int hidden = counting ? 3 : 2;
            int firstHidden = locals.Count - hidden;

            Loop loop = BeginLoop();
            int start = Emit(next, 0, firstHidden);
            depth++;
            AddLocal(name);
            loop.ContinueLocalCount = locals.Count;
            Block(line, "for");
            Expect("end");
            EndStatement();
            PatchAll(loop.Continues);
            PopLocals(depth - 1);
            Emit(Op.Jump, start);
            Patch(start);
            EndLoop(loop);
            PopLocals(depth - 1);
        }

        private void Return()
        {
            at++;
            if (!insideFunction)
            {
                throw Error("'return' only works inside a function");
            }

            if (Current.Kind == TokenKind.NewLine)
            {
                EmitConstant(Value.Nil);
            }
            else
            {
                Expression();
            }

            Emit(Op.Return);
            EndStatement();
        }

        private void LeaveLoop()
        {
            bool isBreak = Current.Text == "break";
            if (loops.Count == 0)
            {
                throw Error($"'{Current.Text}' only works inside a loop");
            }

            at++;
            Loop loop = loops[loops.Count - 1];
            int keep = isBreak ? loop.LocalCount : loop.ContinueLocalCount;
            for (int i = locals.Count; i > keep; i--)
            {
                Emit(Op.Pop);
            }

            (isBreak ? loop.Breaks : loop.Continues).Add(Emit(Op.Jump));
            EndStatement();
        }

        private void ExpressionStatement()
        {
            int line = Current.Line;
            Expression();
            Op? change = ChangeSign();
            if (change == null && !Accept("="))
            {
                Emit(Op.Pop);
                EndStatement();
                return;
            }

            // What was just read is really a target: replace the reading with a writing
            Instruction target = function.Code[function.Code.Count - 1];
            Op? store = target.Op switch
            {
                Op.GetLocal => Op.SetLocal,
                Op.GetGlobal => Op.SetGlobal,
                Op.Index => Op.SetIndex,
                _ => null,
            };
            if (store == null || shortCircuitEnd == function.Code.Count)
            {
                throw new ScriptError("I can only store in a variable, a list item or a map item", line);
            }

            function.Code.RemoveAt(function.Code.Count - 1);
            if (change != null)
            {
                // a += 1 needs the old value too
                if (target.Op == Op.Index)
                {
                    Emit(Op.CopyTwo);
                }

                Emit(target.Op, target.A);
            }

            Expression();
            if (change != null)
            {
                Emit(change.Value);
            }

            Emit(store.Value, target.A);
            Emit(Op.Pop);
            EndStatement();
        }

        private Op? ChangeSign()
        {
            if (Accept("+="))
            {
                return Op.Add;
            }

            if (Accept("-="))
            {
                return Op.Subtract;
            }

            if (Accept("*="))
            {
                return Op.Multiply;
            }

            return Accept("/=") ? Op.Divide : null;
        }

        /// <summary>Reads statements up to 'end' (or 'else' where allowed), leaving that word unread.</summary>
        private void Block(int line, string opener, string alternative = null)
        {
            Enter();
            depth++;
            while (!Check("end") && (alternative == null || !Check(alternative)))
            {
                if (Current.Kind == TokenKind.End)
                {
                    throw new ScriptError($"This '{opener}' has no 'end'", line);
                }

                Statement();
            }

            PopLocals(depth - 1);
            nesting--;
        }

        private Loop BeginLoop()
        {
            Loop loop = new Loop { LocalCount = locals.Count, ContinueLocalCount = locals.Count };
            loops.Add(loop);
            return loop;
        }

        private void EndLoop(Loop loop)
        {
            loops.Remove(loop);
            PatchAll(loop.Breaks);
        }

        // ---- Expressions, from loosest to tightest ----

        private void Expression()
        {
            Enter();
            And();
            while (Accept("or"))
            {
                int skip = Emit(Op.JumpIfTrueKeep);
                And();
                Patch(skip);
                shortCircuitEnd = function.Code.Count;
            }

            nesting--;
        }

        private void And()
        {
            Not();
            while (Accept("and"))
            {
                int skip = Emit(Op.JumpIfFalseKeep);
                Not();
                Patch(skip);
                shortCircuitEnd = function.Code.Count;
            }
        }

        private void Not()
        {
            if (Accept("not"))
            {
                Enter();
                Not();
                nesting--;
                Emit(Op.Not);
                return;
            }

            Comparison();
        }

        private void Comparison()
        {
            Sum();
            while (true)
            {
                Op op;
                switch (Current.Kind == TokenKind.Symbol ? Current.Text : "")
                {
                    case "==": op = Op.Equal; break;
                    case "!=": op = Op.NotEqual; break;
                    case "<": op = Op.Less; break;
                    case "<=": op = Op.LessEqual; break;
                    case ">": op = Op.Greater; break;
                    case ">=": op = Op.GreaterEqual; break;
                    default: return;
                }

                at++;
                Sum();
                Emit(op);
            }
        }

        private void Sum()
        {
            Product();
            while (Check("+") || Check("-"))
            {
                Op op = Current.Text == "+" ? Op.Add : Op.Subtract;
                at++;
                Product();
                Emit(op);
            }
        }

        private void Product()
        {
            Unary();
            while (Check("*") || Check("/") || Check("%"))
            {
                Op op = Current.Text == "*" ? Op.Multiply : Current.Text == "/" ? Op.Divide : Op.Remainder;
                at++;
                Unary();
                Emit(op);
            }
        }

        private void Unary()
        {
            if (Accept("-"))
            {
                Enter();
                Unary();
                nesting--;
                Emit(Op.Negate);
                return;
            }

            Primary();
            while (true)
            {
                if (Accept("("))
                {
                    int count = ArgumentList(")");
                    Emit(Op.Call, count);
                }
                else if (Accept("["))
                {
                    Expression();
                    Expect("]");
                    Emit(Op.Index);
                }
                else if (Accept("."))
                {
                    EmitConstant(Value.Of(ExpectName("a name after the dot")));
                    Emit(Op.Index);
                }
                else
                {
                    return;
                }
            }
        }

        private void Primary()
        {
            Token token = Current;
            at++;
            switch (token.Kind)
            {
                case TokenKind.Number:
                    EmitConstant(Value.Of(token.Number));
                    return;
                case TokenKind.Text:
                    EmitConstant(Value.Of(token.Text));
                    return;
                case TokenKind.Name:
                    ReadName(token);
                    return;
                case TokenKind.Keyword when token.Text is "true" or "false":
                    EmitConstant(Value.Of(token.Text == "true"));
                    return;
                case TokenKind.Keyword when token.Text == "nil":
                    EmitConstant(Value.Nil);
                    return;
                case TokenKind.Symbol when token.Text == "(":
                    Expression();
                    Expect(")");
                    return;
                case TokenKind.Symbol when token.Text == "[":
                    Emit(Op.MakeList, ArgumentList("]"));
                    return;
                case TokenKind.Symbol when token.Text == "{":
                    MapItems();
                    return;
            }

            at--;
            throw Error("I expected a value here, but found " + Describe(token));
        }

        private void ReadName(Token token)
        {
            for (int i = locals.Count - 1; i >= 0; i--)
            {
                if (locals[i].Name == token.Text)
                {
                    Emit(Op.GetLocal, i);
                    return;
                }
            }

            // The program's own names win from the built-in ones, so 'line' and 'text' stay usable
            bool known = globals.ContainsKey(token.Text);
            if (!known && Builtins.All.TryGetValue(token.Text, out Builtin builtin))
            {
                EmitConstant(Value.Of(builtin));
                return;
            }

            int slot = GlobalSlot(token.Text);
            if (!known)
            {
                undeclared.Add(token.Text, token.Line);
            }

            Emit(Op.GetGlobal, slot);
        }

        private int ArgumentList(string close)
        {
            int count = 0;
            SkipLines();
            while (!Check(close))
            {
                Expression();
                count++;
                SkipLines();
                if (!Accept(","))
                {
                    break;
                }

                SkipLines();
            }

            Expect(close);
            return count;
        }

        private void MapItems()
        {
            int count = 0;
            SkipLines();
            while (!Check("}"))
            {
                string key = Current.Kind == TokenKind.Text ? Current.Text : null;
                if (key != null)
                {
                    at++;
                }
                else
                {
                    key = ExpectName("a name for this map item");
                }

                Expect(":");
                EmitConstant(Value.Of(key));
                Expression();
                count++;
                SkipLines();
                if (!Accept(","))
                {
                    break;
                }

                SkipLines();
            }

            Expect("}");
            Emit(Op.MakeMap, count);
        }

        // ---- Helpers ----

        /// <summary>Stops absurdly deep nesting before it can use up the kernel's stack.</summary>
        private void Enter()
        {
            if (++nesting > MaxNesting)
            {
                throw Error("This is nested too deeply");
            }
        }

        private int GlobalSlot(string name)
        {
            if (!globals.TryGetValue(name, out int slot))
            {
                slot = globalValues.Count;
                globals.Add(name, slot);
                globalValues.Add(Value.Nil);
            }

            return slot;
        }

        private void AddLocal(string name) => locals.Add(new Local { Name = name, Depth = depth });

        private void PopLocals(int newDepth)
        {
            depth = newDepth;
            while (locals.Count > 0 && locals[locals.Count - 1].Depth > depth)
            {
                locals.RemoveAt(locals.Count - 1);
                Emit(Op.Pop);
            }
        }

        private int Emit(Op op, int a = 0, int b = 0)
        {
            int line = tokens[at > 0 ? at - 1 : 0].Line;
            function.Code.Add(new Instruction { Op = op, A = a, B = b, Line = line });
            return function.Code.Count - 1;
        }

        private void EmitConstant(Value value)
        {
            function.Constants.Add(value);
            Emit(Op.Constant, function.Constants.Count - 1);
        }

        private void Patch(int jump)
        {
            Instruction instruction = function.Code[jump];
            instruction.A = function.Code.Count;
            function.Code[jump] = instruction;
        }

        private void PatchAll(List<int> jumps)
        {
            foreach (int jump in jumps)
            {
                Patch(jump);
            }
        }

        private void SkipLines()
        {
            while (Current.Kind == TokenKind.NewLine)
            {
                at++;
            }
        }

        private bool Check(string text) => Current.Kind is TokenKind.Symbol or TokenKind.Keyword && Current.Text == text;

        private bool Accept(string text)
        {
            if (!Check(text))
            {
                return false;
            }

            at++;
            return true;
        }

        private void Expect(string text)
        {
            if (!Accept(text))
            {
                throw Error($"I expected '{text}' here, but found {Describe(Current)}");
            }
        }

        private string ExpectName(string what)
        {
            if (Current.Kind != TokenKind.Name)
            {
                throw Error($"I expected {what}, but found {Describe(Current)}");
            }

            return tokens[at++].Text;
        }

        private void EndStatement()
        {
            if (Current.Kind != TokenKind.NewLine)
            {
                throw Error("I expected a new line here, but found " + Describe(Current));
            }

            at++;
        }

        private static string Describe(Token token) => token.Kind switch
        {
            TokenKind.NewLine => "the end of the line",
            TokenKind.End => "the end of the program",
            TokenKind.Text => "a text",
            _ => "'" + token.Text + "'",
        };

        private ScriptError Error(string message) => new ScriptError(message, Current.Line);
    }
}
