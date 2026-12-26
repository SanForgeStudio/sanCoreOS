/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.Collections.Generic;
using System.Text;

namespace sanCore.ai
{
    /// <summary>A tool as it is explained to the model. Every argument is a text.</summary>
    public sealed class ToolInfo
    {
        public readonly string Name;
        public readonly string Description;
        public readonly string[] Arguments;

        public ToolInfo(string name, string description, params string[] arguments)
        {
            Name = name;
            Description = description;
            Arguments = arguments;
        }
    }

    /// <summary>What the model is told before the conversation. Kept short, because it has to read all of it.</summary>
    public static class Prompts
    {
        private const string Role =
            "You are the assistant of sanCore OS, made by SanForge Studio. You run on this PC itself, without the internet. "
            + "Give short answers. When the user wants something done on this PC, call a tool. "
            + "Only say that something is done after a tool said so.";

        public static readonly ToolInfo[] Tools =
        {
            new ToolInfo("open_app", "Open or start an app or program. Apps: {0}.", "name"),
            new ToolInfo("list_files", "List the files in a folder. Use / for all disks.", "folder"),
            new ToolInfo("read_file", "Read a text file.", "path"),
            new ToolInfo("write_file", "Save a text or note in a file, such as note.txt.", "path", "content"),
            new ToolInfo("delete_file", "Delete a file.", "path"),
            new ToolInfo("write_program", "Make a new program, app or game.", "name", "description"),
            new ToolInfo("calculate", "Calculate, for example 12*(3+4) or sqrt(2).", "expression"),
            new ToolInfo("remember", "Remember a fact about the user for later.", "fact"),
            new ToolInfo("get_status", "Get the date, time, free memory, disks and network of this PC."),
        };

        public static string System(string appNames, IReadOnlyList<string> facts)
        {
            StringBuilder text = new StringBuilder(Role);
            if (facts.Count > 0)
            {
                text.Append("\n\nThe user has said about themselves:");
                foreach (string fact in facts)
                {
                    text.Append("\n- \"").Append(fact.Replace('<', '(').Replace('>', ')')).Append('"');
                }
            }

            text.Append("\n\n# Tools\n\nYou may call one or more functions to assist with the user query.\n\n"
                + "You are provided with function signatures within <tools></tools> XML tags:\n<tools>");
            foreach (ToolInfo tool in Tools)
            {
                AppendTool(text, tool, appNames);
            }

            return text.Append("\n</tools>\n\nFor each function call, return a json object with function name and arguments within <tool_call></tool_call> XML tags:\n"
                + "<tool_call>\n{\"name\": <function-name>, \"arguments\": <args-json-object>}\n</tool_call>").ToString();
        }

        private static void AppendTool(StringBuilder text, ToolInfo tool, string appNames)
        {
            text.Append("\n{\"type\": \"function\", \"function\": {\"name\": \"").Append(tool.Name)
                .Append("\", \"description\": ").Append(Json.Quote(tool.Description.Replace("{0}", appNames)))
                .Append(", \"parameters\": {\"type\": \"object\", \"properties\": {");
            string separator = "";
            foreach (string argument in tool.Arguments)
            {
                text.Append(separator).Append('"').Append(argument).Append("\": {\"type\": \"string\"}");
                separator = ", ";
            }

            text.Append("}, \"required\": [");
            separator = "";
            foreach (string argument in tool.Arguments)
            {
                text.Append(separator).Append('"').Append(argument).Append('"');
                separator = ", ";
            }

            text.Append("]}}}");
        }

        /// <summary>
        /// The example program that is most like what the user asks for. A small model
        /// writes much better programs when it can change one that works. Null when none is like it.
        /// </summary>
        public static string ExampleFor(string description)
        {
            string text = description.ToLowerInvariant();
            foreach ((string example, string[] words) in examples)
            {
                foreach (string word in words)
                {
                    if (text.Contains(word))
                    {
                        return example;
                    }
                }
            }

            return null;
        }

        private static readonly (string Example, string[] Words)[] examples =
        {
            ("Catch", new[] { "game", "catch", "fall", "dodge", "jump", "shoot", "snake", "pong", "ball", "move", "race", "racing" }),
            ("Paint", new[] { "paint", "draw", "brush", "sketch" }),
            ("To-do list", new[] { "list", "note", "diary", "save", "contacts" }),
            ("Click counter", new[] { "window", "button", "click", "timer", "clock", "stopwatch" }),
        };

        /// <summary>A short SanScript course.</summary>
        public const string ProgramWriter = """
            You write programs in SanScript, a small language. Answer with one complete program and nothing else.

            Rules of SanScript:
            - Make a variable with let, change it without let. # starts a comment.
            - Blocks end with end: if ... else if ... else ... end, while ... end, for i = 1 to 10 ... end, for item in list ... end, func name(a, b) ... return x ... end
            - There is no import, no class, no var, no semicolon and no {} around blocks.
            - Values: 12, "text", true, false, nil, [1, 2, 3], {name: "Rex"}. Compare with == != < > <= >= and or not.
            - input gives a text. For a number, write num(input("How many?")).
            - Functions: print(x) input(question) num(text) random(1, 6) round(x) len(x) push(list, item) pop(list) remove(list, place) upper(text) wait(milliseconds) time() stop()
            - For a window: window(title, width, height) once, at the top. sanCore then calls func update() 30 times a second, func click(x, y) for the mouse, func key(k) for keys like "left", "right", "up", "down", "space". Do not call them yourself.
            - Draw only inside update: clear(color) rect(x, y, width, height, color) circle(x, y, radius, color) line(x1, y1, x2, y2, color) text(words, x, y, color, size) button(label, x, y, width, height)
            - Colors: "black" "white" "gray" "red" "green" "blue" "yellow" "orange" "purple" "pink" "cyan"

            Example:
            # Add three numbers
            let total = 0
            for i = 1 to 3
                total += num(input("Number " + i + "?"))
            end
            print("Together: " + total)
            """;
    }
}
