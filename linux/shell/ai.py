# Copyright 2025 sanCore, SanForge Studio
# Created By: Sander Kerkhoff
"""The AI that runs on this PC itself, without the internet. Used by the assistant and by 'Change sanCore'."""
import ctypes
import os
import re
from pathlib import Path

FOLDERS = [Path.home() / "Models", Path("/usr/share/sancore/models"), Path("/media") / os.environ.get("USER", ""), Path("/run/live/medium/models")]
MEMORY = Path.home() / ".config" / "sancore" / "memory.txt"
CONTEXT = 16384

# Name, size, the memory the PC needs in GB, what it is for, and where it comes from
DOWNLOADS = [
    ("Small: chat", "1.1 GB", 4, "qwen2.5-1.5b-instruct-q4_k_m.gguf",
     "https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF/resolve/main/qwen2.5-1.5b-instruct-q4_k_m.gguf"),
    ("Medium: chat and changing sanCore", "4.7 GB", 10, "Qwen2.5-Coder-7B-Instruct-Q4_K_M.gguf",
     "https://huggingface.co/bartowski/Qwen2.5-Coder-7B-Instruct-GGUF/resolve/main/Qwen2.5-Coder-7B-Instruct-Q4_K_M.gguf"),
]

SEARCH_BLOCK = re.compile(r"<{5,}\s*SEARCH\s*\n(.*?)\n?={5,}\s*\n(.*?)\n?>{5,}\s*REPLACE", re.DOTALL)

CHANGE_RULES = """You change the source code of a Linux desktop written in Python with GTK 3, and CSS.
Answer with one sentence that says what you changed, and then one or more blocks exactly like this:
<<<<<<< SEARCH
lines that are in the file now, copied exactly, with their spaces
=======
the new lines that take their place
>>>>>>> REPLACE
Keep each block as small as possible. Do not repeat the rest of the file. Change nothing that was not asked."""


class NoModel(Exception):
    pass


def models():
    """All model files on this PC and on USB sticks, the best for code first."""
    found = []
    for folder in FOLDERS:
        if folder.is_dir():
            found += [file for pattern in ("*.gguf", "*/*.gguf") for file in folder.glob(pattern)]
    return sorted(set(found), key=lambda file: ("coder" not in file.name.lower(), -file.stat().st_size))


class LocalAI:
    """A model in memory. Loading takes a moment, so keep one of these."""

    def __init__(self):
        self.model = None
        self.file = None
        self.stop = False

    def load(self, file=None):
        file = file or (models() or [None])[0]
        if file is None:
            raise NoModel("There is no AI model on this PC yet")
        if self.file == file:
            return
        try:
            import llama_cpp
            # The engine has a version for each kind of processor and graphics card. This finds the best one for this PC
            load = llama_cpp.llama_cpp._lib.ggml_backend_load_all_from_path
            load.argtypes = [ctypes.c_char_p]
            load(str(Path(llama_cpp.__file__).parent / "lib").encode())
        except ImportError as error:
            raise NoModel("The AI engine is not installed: " + str(error)) from error
        self.model = None
        cores = len(os.sched_getaffinity(0))
        options = {"model_path": str(file), "n_ctx": CONTEXT, "n_threads": max(1, cores // 2 if cores > 4 else cores), "verbose": False}
        try:
            self.model = llama_cpp.Llama(n_gpu_layers=-1, **options)  # on the graphics card, when it has the memory
        except (ValueError, RuntimeError):
            self.model = llama_cpp.Llama(n_gpu_layers=0, **options)
        self.file = file

    def answer(self, messages, show=lambda text: None, temperature=0.4):
        """Writes an answer. 'show' gets each piece as it comes."""
        self.load(self.file)
        self.stop = False
        text = ""
        for part in self.model.create_chat_completion(messages, stream=True, temperature=temperature, max_tokens=2048):
            piece = part["choices"][0]["delta"].get("content", "")
            if piece:
                text += piece
                show(piece)
            if self.stop:
                break
        return text

    def change(self, name, source, wish, show=lambda text: None):
        """Asks for a change in a file. Returns (what it did, the new source)."""
        messages = [{"role": "system", "content": CHANGE_RULES},
                    {"role": "user", "content": f"The file {name}:\n```\n{source}\n```\n\nChange it like this: {wish}"}]
        answer = self.answer(messages, show, 0)
        return SEARCH_BLOCK.split(answer)[0].strip(), apply_blocks(source, answer)


def apply_blocks(source, answer):
    """Puts the SEARCH and REPLACE blocks of an answer in the source."""
    blocks = SEARCH_BLOCK.findall(answer)
    if not blocks:
        raise ValueError("The AI did not give a change that can be used. Say it in another way, or with more detail")
    for old, new in blocks:
        if source.count(old) == 1:
            source = source.replace(old, new)
            continue
        # Small models often get the spaces at the start of lines wrong
        lines, wanted = source.split("\n"), [line.strip() for line in old.strip("\n").split("\n")]
        places = [n for n in range(len(lines) - len(wanted) + 1) if [line.strip() for line in lines[n:n + len(wanted)]] == wanted]
        if len(places) != 1:
            raise ValueError("The AI wanted to change lines that are not in the file. Try again, or select the lines it is about first")
        place = places[0]
        fresh = new.strip("\n").split("\n")
        indent = len(lines[place]) - len(lines[place].lstrip()) - (len(fresh[0]) - len(fresh[0].lstrip()))
        moved = [" " * indent + line if indent >= 0 else line[min(-indent, len(line) - len(line.lstrip())):] for line in fresh]
        lines[place:place + len(wanted)] = [line if line.strip() else "" for line in moved]
        source = "\n".join(lines)
    return source


def remembered():
    return MEMORY.read_text().strip() if MEMORY.exists() else ""


def remember(fact):
    MEMORY.parent.mkdir(parents=True, exist_ok=True)
    with open(MEMORY, "a") as file:
        file.write(fact.strip() + "\n")
