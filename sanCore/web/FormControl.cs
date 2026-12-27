/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace sanCore.web
{
    public enum ControlKind
    {
        Text,
        Password,
        CheckBox,
        Radio,
        Select,
        Button,
        Hidden,
    }

    /// <summary>A box, a choice or a button in a form, with what the user filled in.</summary>
    public sealed class FormControl
    {
        private const int DefaultCharacters = 20;
        private const int MostCharacters = 60;

        private FormControl(HtmlNode node)
        {
            Node = node;
            Name = node.Get("name");
            Form = node.Ancestor("form");
        }

        public HtmlNode Node { get; }
        public HtmlNode Form { get; }
        public string Name { get; }
        public ControlKind Kind { get; private init; }
        public string Value { get; set; } = "";
        public string Hint { get; private init; } = "";
        public bool IsChecked { get; set; }
        public int Characters { get; private init; } = DefaultCharacters;

        /// <summary>What a list offers: the text to show and the value to send.</summary>
        public IReadOnlyList<(string Label, string Value)> Choices { get; private init; }

        public string Label
        {
            get
            {
                if (Kind == ControlKind.Password)
                {
                    return new string('•', Value.Length);
                }

                if (Kind == ControlKind.Select)
                {
                    foreach ((string label, string value) in Choices)
                    {
                        if (value == Value)
                        {
                            return label;
                        }
                    }
                }

                return Kind == ControlKind.Button ? Hint : Value;
            }
        }

        /// <summary>Makes the control for an element, or returns null when it is not one.</summary>
        public static FormControl For(HtmlNode node)
        {
            switch (node.Tag)
            {
                case "input":
                    return ForInput(node);
                case "textarea":
                    return new FormControl(node) { Kind = ControlKind.Text, Value = node.InnerText(), Hint = node.Get("placeholder"), Characters = MostCharacters };
                case "button":
                    string label = node.InnerText();
                    return new FormControl(node) { Kind = ControlKind.Button, Value = node.Get("value"), Hint = label != "" ? label : FirstOf(node.Get("aria-label"), node.Get("title"), "Send") };
                case "select":
                    return ForSelect(node);
                default:
                    return null;
            }
        }

        private static FormControl ForInput(HtmlNode node)
        {
            string value = node.Get("value");
            switch (node.Get("type").ToLowerInvariant())
            {
                case "hidden":
                    return new FormControl(node) { Kind = ControlKind.Hidden, Value = value };
                case "submit" or "image" or "button" or "reset":
                    return new FormControl(node) { Kind = ControlKind.Button, Value = value, Hint = FirstOf(value, node.Get("alt"), "Send") };
                case "checkbox":
                    return new FormControl(node) { Kind = ControlKind.CheckBox, Value = FirstOf(value, "on"), IsChecked = node.Has("checked") };
                case "radio":
                    return new FormControl(node) { Kind = ControlKind.Radio, Value = FirstOf(value, "on"), IsChecked = node.Has("checked") };
                default:
                    bool isPassword = node.Get("type").Equals("password", StringComparison.OrdinalIgnoreCase);
                    int size = int.TryParse(node.Get("size"), out int given) && given > 0 ? Math.Min(given, MostCharacters) : DefaultCharacters;
                    return new FormControl(node)
                    {
                        Kind = isPassword ? ControlKind.Password : ControlKind.Text,
                        Value = value,
                        Hint = node.Get("placeholder"),
                        Characters = size,
                    };
            }
        }

        private static FormControl ForSelect(HtmlNode node)
        {
            List<(string Label, string Value)> choices = new List<(string, string)>();
            string chosen = null;
            foreach (HtmlNode option in node.Descendants())
            {
                if (option.Tag == "option")
                {
                    string label = option.InnerText();
                    string value = option.Has("value") ? option.Get("value") : label;
                    choices.Add((label, value));
                    if (option.Has("selected"))
                    {
                        chosen = value;
                    }
                }
            }

            return new FormControl(node) { Kind = ControlKind.Select, Choices = choices, Value = chosen ?? (choices.Count > 0 ? choices[0].Value : "") };
        }

        /// <summary>The answers of a form, written the way every browser sends them.</summary>
        public static string Answers(IEnumerable<FormControl> controls, HtmlNode form, FormControl pressed)
        {
            StringBuilder answers = new StringBuilder();
            foreach (FormControl control in controls)
            {
                bool counts = control.Kind switch
                {
                    ControlKind.Button => control == pressed,
                    ControlKind.CheckBox or ControlKind.Radio => control.IsChecked,
                    _ => true,
                };
                if (counts && control.Form == form && control.Name != "" && !control.Node.Has("disabled"))
                {
                    answers.Append(answers.Length > 0 ? "&" : "").Append(WebUtility.UrlEncode(control.Name)).Append('=').Append(WebUtility.UrlEncode(control.Value));
                }
            }

            return answers.ToString();
        }

        private static string FirstOf(params string[] texts) => Array.Find(texts, text => text != "") ?? "";
    }
}
