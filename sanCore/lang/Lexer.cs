/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace sanCore.lang
{
    public enum TokenKind
    {
        Number,
        Text,
        Name,
        Keyword,
        Symbol,
        Comment,
        NewLine,
        End,
    }

    public readonly struct Token
    {
        public readonly TokenKind Kind;
        public readonly string Text;
        public readonly double Number;
        public readonly int Line;
        public readonly int Start;
        public readonly int Length;

        public Token(TokenKind kind, string text, double number, int line, int start, int length)
        {
            Kind = kind;
            Text = text;
            Number = number;
            Line = line;
            Start = start;
            Length = length;
        }
    }

    /// <summary>Splits source text into tokens. The editor uses it too, for colors.</summary>
    public static class Lexer
    {
        public static readonly HashSet<string> Keywords = new HashSet<string>
        {
            "let", "func", "return", "if", "else", "while", "for", "to", "step", "in",
            "break", "continue", "end", "and", "or", "not", "true", "false", "nil",
        };

        private static readonly string[] symbols =
        {
            "==", "!=", "<=", ">=", "+=", "-=", "*=", "/=", "<", ">", "=", "+", "-", "*", "/", "%", "(", ")", "[", "]", "{", "}", ",", ":", ".",
        };

        /// <summary>
        /// Reads all tokens. When <paramref name="forDisplay"/> is set, comments are kept
        /// and mistakes are skipped instead of reported, because the user is still typing.
        /// </summary>
        public static List<Token> Read(string source, bool forDisplay = false)
        {
            List<Token> tokens = new List<Token>();
            int line = 1;
            int at = 0;
            while (at < source.Length)
            {
                char c = source[at];
                int start = at;
                if (c == '\n')
                {
                    tokens.Add(new Token(TokenKind.NewLine, "", 0, line, at++, 1));
                    line++;
                }
                else if (char.IsWhiteSpace(c))
                {
                    at++;
                }
                else if (c == '#' || (c == '/' && at + 1 < source.Length && source[at + 1] == '/'))
                {
                    while (at < source.Length && source[at] != '\n')
                    {
                        at++;
                    }

                    if (forDisplay)
                    {
                        tokens.Add(new Token(TokenKind.Comment, "", 0, line, start, at - start));
                    }
                }
                else if (char.IsAsciiDigit(c))
                {
                    at = EndOfNumber(source, at);
                    string digits = source.Substring(start, at - start);
                    double number = double.Parse(digits, NumberStyles.Float, CultureInfo.InvariantCulture);
                    tokens.Add(new Token(TokenKind.Number, digits, number, line, start, at - start));
                }
                else if (IsNameStart(c))
                {
                    while (at < source.Length && (IsNameStart(source[at]) || char.IsAsciiDigit(source[at])))
                    {
                        at++;
                    }

                    string name = source.Substring(start, at - start);
                    tokens.Add(new Token(Keywords.Contains(name) ? TokenKind.Keyword : TokenKind.Name, name, 0, line, start, at - start));
                }
                else if (c == '"')
                {
                    string text = ReadText(source, ref at, line, forDisplay);
                    tokens.Add(new Token(TokenKind.Text, text, 0, line, start, at - start));
                }
                else
                {
                    string symbol = FindSymbol(source, at);
                    if (symbol == null)
                    {
                        if (!forDisplay)
                        {
                            throw new ScriptError("I don't know the character " + c, line);
                        }

                        at++;
                        continue;
                    }

                    at += symbol.Length;
                    tokens.Add(new Token(TokenKind.Symbol, symbol, 0, line, start, symbol.Length));
                }
            }

            tokens.Add(new Token(TokenKind.NewLine, "", 0, line, at, 0));
            tokens.Add(new Token(TokenKind.End, "", 0, line, at, 0));
            return tokens;
        }

        private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_';

        private static int EndOfNumber(string source, int at)
        {
            while (at < source.Length && char.IsAsciiDigit(source[at]))
            {
                at++;
            }

            if (at + 1 < source.Length && source[at] == '.' && char.IsAsciiDigit(source[at + 1]))
            {
                at++;
                while (at < source.Length && char.IsAsciiDigit(source[at]))
                {
                    at++;
                }
            }

            return at;
        }

        private static string ReadText(string source, ref int at, int line, bool forDisplay)
        {
            StringBuilder text = new StringBuilder();
            at++;
            while (at < source.Length && source[at] != '"' && source[at] != '\n')
            {
                char c = source[at++];
                if (c == '\\' && at < source.Length && source[at] != '\n')
                {
                    char escaped = source[at++];
                    c = escaped switch
                    {
                        'n' => '\n',
                        't' => '\t',
                        _ => escaped,
                    };
                }

                text.Append(c);
            }

            if (at < source.Length && source[at] == '"')
            {
                at++;
            }
            else if (!forDisplay)
            {
                throw new ScriptError("This text has no closing \"", line);
            }

            return text.ToString();
        }

        private static string FindSymbol(string source, int at)
        {
            foreach (string symbol in symbols)
            {
                if (string.CompareOrdinal(source, at, symbol, 0, symbol.Length) == 0)
                {
                    return symbol;
                }
            }

            return null;
        }
    }
}
