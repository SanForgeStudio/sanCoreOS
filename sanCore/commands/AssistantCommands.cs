/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using sanCore.ai;
using sanCore.core;

namespace sanCore.commands
{
    /// <summary>The assistant in the terminal and in text mode.</summary>
    public static class AssistantCommands
    {
        private const string Forget = "forget ";

        private static ITermOutput asking;

        public static void Ask(string text)
        {
            if (text == "memory")
            {
                ShowMemory();
            }
            else if (text.StartsWith(Forget))
            {
                ForgetFact(text.Substring(Forget.Length));
            }
            else if (Assistant.State is AssistantState.Loading or AssistantState.Busy)
            {
                Kernel.error("The assistant is busy");
            }
            else if (Assistant.State == AssistantState.NoModel)
            {
                LoadAndAsk(text);
            }
            else if (text == "new")
            {
                Assistant.StartConversation(Started(Term.Output, ""));
            }
            else
            {
                Send(text, Term.Output);
            }
        }

        /// <summary>Stops the answer that is printed to this terminal.</summary>
        public static void StopIn(ITermOutput output)
        {
            if (asking == output)
            {
                Assistant.Cancel();
            }
        }

        private static void LoadAndAsk(string text)
        {
            List<ModelFile> models = ModelLibrary.List();
            if (models.Count == 0)
            {
                Kernel.error("There is no AI model. Put a .gguf file on a FAT32 USB stick, for example qwen2.5-1.5b-instruct-q4_0.gguf");
                return;
            }

            ModelFile model = models.Find(file => !file.IsForPrograms) ?? models[0];
            asking = Term.Output;
            Term.WriteLine($"Loading {model.Name}, {model.SizeMB} MB. This can take a minute...");
            Assistant.Load(model, Started(Term.Output, text == "new" ? "" : text));
        }

        private static Action<string> Started(ITermOutput output, string question) => problem =>
        {
            if (problem != null)
            {
                output.Write(problem + "\n", ConsoleColor.Red);
            }
            else
            {
                Send(question, output);
            }
        };

        private static void Send(string text, ITermOutput output)
        {
            asking = output;
            if (text == "")
            {
                output.Write("The assistant is ready. Type: ai (your question)\n", ConsoleColor.Gray);
                return;
            }

            Assistant.Send(text, new TermView(output));
        }

        private static void ShowMemory()
        {
            Memory.Load();
            for (int i = 0; i < Memory.Facts.Count; i++)
            {
                Term.WriteLine($"{i + 1}. {Memory.Facts[i]}");
            }

            if (Memory.Facts.Count == 0)
            {
                Term.WriteLine("Nothing yet. Say: ai remember that my name is ...");
            }
        }

        private static void ForgetFact(string number)
        {
            Memory.Load();
            if (!int.TryParse(number, out int index) || index < 1 || index > Memory.Facts.Count)
            {
                Kernel.error("Usage: ai forget 'number from ai memory'");
                return;
            }

            Term.WriteLine("Forgotten: " + Memory.Facts[index - 1]);
            Memory.RemoveAt(index - 1);
        }

        private sealed class TermView : IAssistantView
        {
            private readonly ITermOutput output;

            public TermView(ITermOutput output)
            {
                this.output = output;
            }

            public void Write(string piece) => output.Write(piece, ConsoleColor.White);

            public void Note(string text) => output.Write("[" + text + "]\n", ConsoleColor.DarkGray);

            public void Ask(string question, Action<bool> answer)
            {
                output.Write(question + " Type yes to allow it.\n", ConsoleColor.Yellow);
                Term.ReadLine(line => answer(line.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase)));
            }

            public void Finished() => output.Write("\n", ConsoleColor.Gray);
        }
    }
}
