/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using Cosmos.Kernel.System.Graphics;
using sanCore.ai;
using sanCore.gui;

namespace sanCore.apps
{
    /// <summary>A conversation with the assistant, and a page with what it remembers.</summary>
    public sealed class AssistantApp : Window, IAssistantView
    {
        private const int WindowWidth = 780;
        private const int WindowHeight = 540;
        private const int ToolbarHeight = 44;
        private const int BottomHeight = 52;
        private const int Margin = 8;
        private const int ButtonHeight = 28;
        private const int RowHeight = 32;
        private const int ForgetWidth = 80;
        private const int MostModels = 6;

        private static readonly Color answerColor = Color.FromArgb(222, 226, 234);
        private static readonly Color questionColor = Color.FromArgb(110, 200, 226);
        private static readonly Color askColor = Color.FromArgb(240, 200, 90);

        private readonly OutputPane output;
        private readonly TextField question;
        private readonly Button sendButton;
        private readonly Button newButton;
        private readonly Button memoryButton;
        private readonly Button unloadButton;
        private readonly Button yesButton;
        private readonly Button noButton;
        private readonly List<Button> modelButtons = new List<Button>();
        private List<ModelFile> models = new List<ModelFile>();

        private Action<bool> pendingAnswer;
        private bool isAnswering; // the last thing in the output is a piece of the answer
        private bool showsMemory;
        private int memoryScroll;
        private string shownActivity = "";
        private AssistantState shownState;

        public AssistantApp() : base("Assistant", WindowWidth, WindowHeight)
        {
            int bottom = Surface.Height - BottomHeight + Margin;
            output = new OutputPane(new Rectangle(0, ToolbarHeight, Width, Surface.Height - ToolbarHeight - BottomHeight));
            question = new TextField { Hint = "Ask something, or: remember that ...", Area = new Rectangle(Margin, bottom, Width - 116, BottomHeight - 2 * Margin), OnEnter = Send };
            Fields.Add(question);
            sendButton = AddButton("Send", new Rectangle(Width - 100, bottom, 92, BottomHeight - 2 * Margin), SendOrStop, true);
            newButton = AddButton("New chat", new Rectangle(Margin, Margin, 100, ButtonHeight), StartNew, false);
            memoryButton = AddButton("Memory", new Rectangle(116, Margin, 100, ButtonHeight), ToggleMemory, false);
            unloadButton = AddButton("Close model", new Rectangle(224, Margin, 120, ButtonHeight), Unload, false);
            yesButton = AddButton("Yes", new Rectangle(Width - 200, bottom, 92, BottomHeight - 2 * Margin), () => AnswerQuestion(true), true);
            noButton = AddButton("No", new Rectangle(Width - 100, bottom, 92, BottomHeight - 2 * Margin), () => AnswerQuestion(false), false);
            for (int i = 0; i < MostModels; i++)
            {
                int index = i;
                modelButtons.Add(AddButton("", new Rectangle(40, 150 + i * 44, Width - 80, 36), () => LoadModel(models[index]), false));
            }

            Memory.Load();
            if (Assistant.State != AssistantState.NoModel)
            {
                Show("The assistant is on. What can I do for you?", Theme.Muted);
            }

            LookForModels();
            UpdateControls();
        }

        // ---- What the assistant says ----

        public void Write(string piece)
        {
            if (isAnswering)
            {
                output.Append(piece, answerColor);
            }
            else
            {
                output.Add(piece, answerColor);
            }

            isAnswering = true;
            NeedsRedraw = true;
        }

        public void Note(string text) => Show(text, Theme.Muted);

        public void Ask(string text, Action<bool> answer)
        {
            Show(text, askColor);
            pendingAnswer = answer;
            UpdateControls();
        }

        public void Finished()
        {
            Show("", Theme.Muted);
            UpdateControls();
        }

        // ---- Window ----

        public override void Frame()
        {
            if (shownActivity != Assistant.Activity || shownState != Assistant.State)
            {
                UpdateControls();
            }
        }

        public override void Tick()
        {
            if (Assistant.State == AssistantState.NoModel)
            {
                LookForModels(); // a stick may have been plugged in
            }
        }

        public override bool AllowClose()
        {
            if (Assistant.State is AssistantState.Busy)
            {
                Assistant.Cancel();
            }

            AnswerQuestion(false);
            return true;
        }

        public override void Scrolled(int lines)
        {
            NeedsRedraw = true;
            if (showsMemory)
            {
                memoryScroll = Math.Clamp(memoryScroll - lines, 0, Math.Max(0, Memory.Facts.Count - MemoryRows));
            }
            else
            {
                output.Scrolled(lines);
            }
        }

        protected override void Clicked(int x, int y)
        {
            int row = (y - ToolbarHeight) / RowHeight + memoryScroll;
            if (showsMemory && y >= ToolbarHeight && x >= Width - ForgetWidth && row < Memory.Facts.Count)
            {
                Memory.RemoveAt(row);
                Scrolled(0);
            }
        }

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            string status = Assistant.State switch
            {
                AssistantState.NoModel => "",
                AssistantState.Ready => Assistant.ModelName,
                _ when pendingAnswer != null => "Waiting for your answer",
                _ => Assistant.Activity + "...",
            };
            int width = Theme.Sans.MeasureString(status, Theme.Small);
            canvas.DrawString(status, Theme.Sans, Theme.Small, Theme.Muted, Width - width - 12, 14);
            if (showsMemory)
            {
                DrawMemory(canvas);
            }
            else if (Assistant.State == AssistantState.NoModel)
            {
                DrawStart(canvas);
            }
            else
            {
                output.Draw(canvas);
            }
        }

        private int MemoryRows => (Surface.Height - ToolbarHeight - BottomHeight) / RowHeight;

        private void DrawMemory(Canvas canvas)
        {
            Theme.Fill(canvas, Theme.Background, new Rectangle(0, ToolbarHeight, Width, Surface.Height - ToolbarHeight - BottomHeight));
            for (int row = 0; row < MemoryRows && row + memoryScroll < Memory.Facts.Count; row++)
            {
                Rectangle area = new Rectangle(0, ToolbarHeight + row * RowHeight, Width, RowHeight);
                string fact = Theme.Fit(Memory.Facts[row + memoryScroll], Theme.Sans, Theme.Normal, Width - ForgetWidth - 24);
                Theme.TextLeft(canvas, fact, Theme.Sans, Theme.Normal, Theme.Text, 12, area);
                Theme.TextLeft(canvas, "Forget", Theme.Sans, Theme.Small, Theme.Accent, Width - ForgetWidth + 12, area);
            }

            string kept = Memory.IsKept ? "Saved on your disk, in ai/memory.txt." : "Gone after a restart. To keep it, press Allow saving for a disk in Files.";
            string text = Memory.Facts.Count == 0 ? "Nothing yet. Tell the assistant: remember that ..." : kept;
            canvas.DrawString(text, Theme.Sans, Theme.Normal, Theme.Muted, 12, Surface.Height - BottomHeight + 16);
        }

        private void DrawStart(Canvas canvas)
        {
            string[] lines = models.Count > 0
                ? new[] { "Choose a model to start. It runs on this PC, and nothing leaves it." }
                : new[]
                {
                    "The assistant needs an AI model: a .gguf file.",
                    "Download qwen2.5-1.5b-instruct-q4_0.gguf from huggingface.co, and copy it to",
                    "a USB stick with FAT32. Then plug the stick in. The PC needs 2 GB of memory or more.",
                };
            for (int i = 0; i < lines.Length; i++)
            {
                canvas.DrawString(lines[i], Theme.Sans, Theme.Normal, i == 0 ? Theme.Text : Theme.Muted, 40, 76 + i * 24);
            }
        }

        private Button AddButton(string label, Rectangle area, Action onClick, bool isMain)
        {
            Button button = new Button { Label = label, Area = area, OnClick = onClick };
            if (isMain)
            {
                button.Color = Theme.Accent;
                button.HoverColor = Theme.AccentHover;
            }

            Buttons.Add(button);
            return button;
        }

        private void UpdateControls()
        {
            shownState = Assistant.State;
            shownActivity = Assistant.Activity;
            bool hasModel = shownState != AssistantState.NoModel;
            bool isReady = shownState == AssistantState.Ready;
            bool asks = pendingAnswer != null && !showsMemory;
            question.Hidden = !hasModel || showsMemory || asks;
            sendButton.Hidden = question.Hidden;
            sendButton.Label = isReady ? "Send" : "Stop";
            yesButton.Hidden = !asks;
            noButton.Hidden = !asks;
            newButton.Hidden = !isReady || showsMemory;
            unloadButton.Hidden = !isReady || showsMemory;
            memoryButton.Label = showsMemory ? "Back" : "Memory";
            for (int i = 0; i < modelButtons.Count; i++)
            {
                modelButtons[i].Hidden = hasModel || showsMemory || i >= models.Count;
                modelButtons[i].Label = i < models.Count ? $"{models[i].Name}  ({models[i].SizeMB} MB)" : "";
            }

            if (question.Hidden)
            {
                Typing = null;
            }

            NeedsRedraw = true;
        }

        private void Show(string text, Color color)
        {
            isAnswering = false;
            output.Add(text, color);
            NeedsRedraw = true;
        }

        private void LookForModels()
        {
            models = ModelLibrary.List();
            UpdateControls();
        }

        private void LoadModel(ModelFile model)
        {
            Show($"Starting {model.Name}...", Theme.Muted);
            Assistant.Load(model, problem =>
            {
                if (problem != null)
                {
                    Desktop.Current.ShowToast(problem);
                }

                Started(problem);
            });
            UpdateControls();
            Typing = question.Hidden ? null : question;
        }

        private void StartNew()
        {
            output.Clear();
            Assistant.StartConversation(Started);
            UpdateControls();
        }

        private void Started(string problem)
        {
            if (problem == null)
            {
                Show("Hello! I can answer questions, open apps, find and write files, and make small programs. Small models make mistakes, so check what matters.\n", Theme.Muted);
            }

            UpdateControls();
            Typing = question.Hidden ? null : question;
        }

        private void Unload()
        {
            Assistant.Unload();
            output.Clear();
            LookForModels();
        }

        private void ToggleMemory()
        {
            showsMemory = !showsMemory;
            memoryScroll = 0;
            UpdateControls();
        }

        private void SendOrStop()
        {
            if (Assistant.State != AssistantState.Ready)
            {
                Assistant.Cancel();
            }
            else
            {
                Send();
            }
        }

        private void Send()
        {
            string text = question.Text.Trim();
            if (text != "" && Assistant.State == AssistantState.Ready)
            {
                question.Text = "";
                Show("> " + text, questionColor);
                Assistant.Send(text, this);
                UpdateControls();
            }
        }

        private void AnswerQuestion(bool isAllowed)
        {
            Action<bool> answer = pendingAnswer;
            pendingAnswer = null;
            if (answer != null)
            {
                Show(isAllowed ? "> Yes" : "> No", questionColor);
                answer(isAllowed);
            }

            UpdateControls();
            Typing = question.Hidden ? null : question;
        }
    }
}
