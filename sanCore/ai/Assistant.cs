/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using sanCore.core;
using sanCore.hardware;

namespace sanCore.ai
{
    /// <summary>Where the assistant talks to the user: its window, or the terminal.</summary>
    public interface IAssistantView
    {
        /// <summary>The next piece of the answer.</summary>
        void Write(string piece);

        /// <summary>Something that is not part of the answer, such as which tool is used.</summary>
        void Note(string text);

        /// <summary>A question from sanCore itself, before something is changed or deleted.</summary>
        void Ask(string question, Action<bool> answer);

        /// <summary>The answer is complete.</summary>
        void Finished();
    }

    public enum AssistantState
    {
        NoModel,
        Loading,
        Ready,
        Busy,
    }

    /// <summary>
    /// The assistant of sanCore. The model calculates on its own thread; its tools
    /// and everything the user sees run on the main thread. Use it only from there.
    /// </summary>
    public static class Assistant
    {
        private const int WantedContext = 4096;
        private const int CoderContext = 3072;
        private const int AnswerRoom = 700;
        private const int MaxToolRounds = 5;
        private const int FactsAtStart = 15;
        private const int FactsPerQuestion = 3;
        private const float Temperature = 0.2f;

        private static readonly object gate = new object();
        private static readonly List<string> pieces = new List<string>();

        private static LanguageModel model;
        private static ModelSession session;
        private static Conversation conversation;
        private static HashSet<string> factsInPrompt = new HashSet<string>();
        private static IAssistantView view;
        private static volatile bool isCancelled;

        public static AssistantState State { get; private set; }

        /// <summary>What it is doing now, for the user.</summary>
        public static string Activity { get; private set; } = "";

        public static string ModelName { get; private set; } = "";

        /// <summary>Loads a model. <paramref name="done"/> gets what went wrong, or null.</summary>
        public static void Load(ModelFile file, Action<string> done)
        {
            Unload();
            State = AssistantState.Loading;
            Activity = "Loading";
            isCancelled = false;
            GC.Collect();
            Background.RunSteps(LoadSteps(file, WantedContext, loaded => model = loaded), error =>
            {
                if (error != null)
                {
                    State = AssistantState.NoModel;
                    done(error.Message);
                    return;
                }

                ModelName = file.Name;
                session = new ModelSession(model);
                StartConversation(done);
            });
        }

        /// <summary>Gives the memory of the model back.</summary>
        public static void Unload()
        {
            if (State is AssistantState.Loading or AssistantState.Busy)
            {
                throw new InvalidOperationException("The assistant is busy");
            }

            model?.Dispose();
            model = null;
            session = null;
            conversation = null;
            State = AssistantState.NoModel;
        }

        /// <summary>Forgets the conversation, but not what it was asked to remember.</summary>
        public static void StartConversation(Action<string> done)
        {
            Memory.Load();
            List<string> facts = Memory.Facts.TakeLast(FactsAtStart).ToList();
            factsInPrompt = new HashSet<string>(facts);
            conversation = new Conversation(session, Prompts.System(string.Join(", ", AssistantTools.AppNames), facts));

            // Reading the instructions now makes the first answer come sooner
            State = AssistantState.Loading;
            Activity = "Getting ready";
            isCancelled = false;
            IReadOnlyList<int> prompt = conversation.SystemPrompt();
            Background.Run(
                () =>
                {
                    session.Read(prompt, part => Activity = $"Getting ready, {part * 100:0}%", () => isCancelled);
                    return true;
                },
                (_, error) =>
                {
                    State = error == null ? AssistantState.Ready : AssistantState.NoModel;
                    done(error?.Message);
                });
        }

        public static void Send(string text, IAssistantView target)
        {
            if (State != AssistantState.Ready)
            {
                target.Note("The assistant is busy.");
                target.Finished();
                return;
            }

            view = target;
            isCancelled = false;
            State = AssistantState.Busy;
            AssistantTools.LearnFrom(text, view);

            // Facts that are not in the instructions, but do have to do with this question
            List<string> facts = Memory.Find(text, FactsPerQuestion).Where(factsInPrompt.Add).ToList();
            conversation.AddQuestion(facts.Count == 0 ? text : $"(You remember: {string.Join(" ", facts)})\n{text}");
            Continue(0);
        }

        public static void Cancel() => isCancelled = true;

        /// <summary>Shows what the model has written since the last time.</summary>
        public static void Poll()
        {
            string text;
            lock (gate)
            {
                if (pieces.Count == 0)
                {
                    return;
                }

                text = string.Concat(pieces);
                pieces.Clear();
            }

            Activity = "Answering";
            view.Write(text);
        }

        /// <summary>
        /// Writes a program, with a model made for programming when there is one on
        /// a disk and it fits. <paramref name="done"/> is called on the main thread.
        /// </summary>
        internal static void WriteProgram(string description, string example, Action<ProgramWriter> done)
        {
            ModelFile coderFile = ModelLibrary.List().Find(file => file.IsForPrograms && file.Name != ModelName);
            if (coderFile == null)
            {
                WriteProgram(session, null, description, example, done);
                return;
            }

            LanguageModel coder = null;
            view.Note("Using " + coderFile.Name + " for this.");
            Background.RunSteps(LoadSteps(coderFile, CoderContext, loaded => coder = loaded), error =>
            {
                if (isCancelled)
                {
                    coder?.Dispose();
                    Finish("Stopped.");
                    return;
                }

                if (error != null)
                {
                    view.Note($"{error.Message} Using {ModelName} instead.");
                }

                WriteProgram(coder == null ? session : new ModelSession(coder), coder, description, example, done);
            });
        }

        private static void WriteProgram(ModelSession writing, LanguageModel temporary, string description, string example, Action<ProgramWriter> done)
        {
            ProgramWriter writer = new ProgramWriter(writing);
            Activity = "Writing a program";
            Background.Run(
                () =>
                {
                    writer.Write(description, example, lines => Activity = $"Writing a program, line {lines}", () => isCancelled);
                    return true;
                },
                (_, error) =>
                {
                    temporary?.Dispose();
                    if (error != null || isCancelled)
                    {
                        Finish(error?.Message ?? "Stopped.");
                    }
                    else
                    {
                        done(writer);
                    }
                });
        }

        private static void Continue(int round)
        {
            List<int> prompt;
            try
            {
                prompt = conversation.Prompt(AnswerRoom);
            }
            catch (InvalidOperationException e)
            {
                conversation.Undo();
                Finish(e.Message);
                return;
            }

            Activity = "Thinking";
            AnswerFilter filter = new AnswerFilter(piece =>
            {
                lock (gate)
                {
                    pieces.Add(piece);
                }
            });
            Background.Run(
                () =>
                {
                    List<int> answer = session.Answer(prompt, Temperature, AnswerRoom, filter.Add, () => isCancelled || filter.IsComplete);
                    filter.Finish();
                    return answer;
                },
                (answer, error) =>
                {
                    Poll();
                    if (error != null)
                    {
                        conversation.Undo();
                        Finish(error.Message);
                        return;
                    }

                    conversation.AddAnswer(answer);
                    if (filter.ToolCall == null || isCancelled || round >= MaxToolRounds)
                    {
                        Finish(isCancelled ? "Stopped." : null);
                        return;
                    }

                    AssistantTools.Run(filter.ToolCall, view, result =>
                    {
                        conversation.AddToolResult(result);
                        Continue(round + 1);
                    });
                });
        }

        private static void Finish(string note)
        {
            if (note != null)
            {
                view.Note(note);
            }

            State = AssistantState.Ready;
            Activity = "";
            view.Finished();
        }

        private static IEnumerator<bool> LoadSteps(ModelFile file, int context, Action<LanguageModel> done)
        {
            using FileStream stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
            long freeBytes = (long)SystemInfo.FreeMemoryMB << 20;
            using IEnumerator<bool> steps = LanguageModel.Load(stream, context, freeBytes, part => Activity = $"Loading, {part * 100:0}%", done);
            while (steps.MoveNext())
            {
                if (isCancelled)
                {
                    throw new OperationCanceledException("Stopped.");
                }

                yield return true;
            }
        }
    }
}
