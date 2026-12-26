/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Globalization;

namespace sanCore.apps
{
    /// <summary>
    /// The arithmetic behind the calculator window. Works like a pocket
    /// calculator: operators apply in the order they are pressed. Uses decimal,
    /// so 0.1 + 0.2 is exactly 0.3.
    /// </summary>
    public sealed class Calculator
    {
        private const int MaxDigits = 16;

        private decimal stored;
        private decimal repeatOperand;
        private char pending;
        private char repeatOperator;
        private bool startNewNumber = true; // the next digit replaces the display
        private bool hasOperand;            // the display holds a number for the pending operator
        private bool failed;

        public string Display { get; private set; } = "0";

        /// <summary>The first half of an unfinished sum, such as "12 +".</summary>
        public string History => pending == '\0' ? "" : Format(stored) + " " + pending;

        /// <summary>Accepts 0-9 . + - * / = % N (negate) B (backspace) C (clear).</summary>
        public void Press(char key)
        {
            if (failed)
            {
                Clear();
            }

            try
            {
                switch (key)
                {
                    case >= '0' and <= '9':
                    case '.':
                        Type(key);
                        break;
                    case '+' or '-' or '*' or '/':
                        ChooseOperator(key);
                        break;
                    case '=':
                        Evaluate();
                        break;
                    case '%':
                        Show(Current / 100);
                        break;
                    case 'N':
                        Negate();
                        break;
                    case 'B':
                        Backspace();
                        break;
                    case 'C':
                        Clear();
                        break;
                }
            }
            catch (DivideByZeroException)
            {
                Fail("Cannot divide by zero");
            }
            catch (OverflowException)
            {
                Fail("Number too large");
            }
        }

        private decimal Current => decimal.Parse(Display, NumberStyles.Float, CultureInfo.InvariantCulture);

        private void Type(char key)
        {
            if (startNewNumber)
            {
                Display = "0";
                startNewNumber = false;
                hasOperand = true;
            }

            if (key == '.')
            {
                if (!Display.Contains('.'))
                {
                    Display += ".";
                }
            }
            else if (Display == "0" || Display == "-0")
            {
                Display = Display.Substring(0, Display.Length - 1) + key;
            }
            else if (Display.Length < MaxDigits)
            {
                Display += key;
            }
        }

        private void ChooseOperator(char key)
        {
            // Pressing another operator before a second number just swaps the operator
            if (pending != '\0' && hasOperand)
            {
                Show(Apply(stored, pending, Current));
            }

            stored = Current;
            pending = key;
            repeatOperator = '\0';
            startNewNumber = true;
            hasOperand = false;
        }

        private void Evaluate()
        {
            if (pending != '\0')
            {
                repeatOperator = pending;
                repeatOperand = Current;
                pending = '\0';
                Show(Apply(stored, repeatOperator, repeatOperand));
            }
            else if (repeatOperator != '\0')
            {
                // Pressing = again repeats the last step
                Show(Apply(Current, repeatOperator, repeatOperand));
            }

            startNewNumber = true;
        }

        private void Negate()
        {
            if (startNewNumber)
            {
                Show(-Current);
            }
            else
            {
                // Still typing: flip the sign and let more digits follow
                Display = Display.StartsWith('-') ? Display.Substring(1) : "-" + Display;
            }
        }

        private void Backspace()
        {
            if (startNewNumber)
            {
                return;
            }

            Display = Display.Substring(0, Display.Length - 1);
            if (Display == "" || Display == "-")
            {
                Display = "0";
            }
        }

        private void Clear()
        {
            Display = "0";
            stored = 0;
            pending = '\0';
            repeatOperator = '\0';
            startNewNumber = true;
            hasOperand = false;
            failed = false;
        }

        private void Fail(string message)
        {
            Clear();
            Display = message;
            failed = true;
        }

        private void Show(decimal value)
        {
            Display = Format(value);
            startNewNumber = true;
            hasOperand = true;
        }

        private static decimal Apply(decimal left, char operation, decimal right) => operation switch
        {
            '+' => left + right,
            '-' => left - right,
            '*' => left * right,
            _ => left / right,
        };

        private static string Format(decimal value)
        {
            string text = value.ToString("0.############", CultureInfo.InvariantCulture);
            return text.Length <= MaxDigits + 2 ? text : ((double)value).ToString("0.########e+0", CultureInfo.InvariantCulture);
        }
    }
}
