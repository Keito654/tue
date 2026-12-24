"""A small language server for check_lsp.py. It knows every word in the .fk files of the folder, and says that the word "bad" is an error."""
import glob, json, os, re, sys
from urllib.parse import quote, unquote

texts = {}


def send(message):
    data = json.dumps({"jsonrpc": "2.0", **message}).encode()
    sys.stdout.buffer.write(b"Content-Length: %d\r\n\r\n" % len(data) + data)
    sys.stdout.buffer.flush()


def receive():
    length = 0
    while line := sys.stdin.buffer.readline().strip(): length = int(line.split(b":")[1])
    return json.loads(sys.stdin.buffer.read(length)) if length else None


def units(text): return len(text.encode("utf-16-le")) // 2


def position(text, index):
    line = text.count("\n", 0, index)
    return {"line": line, "character": units(text[text.rfind("\n", 0, index) + 1:index])}


def index(text, at):
    start = 0
    for _ in range(at["line"]): start = text.index("\n", start) + 1
    return start + len(text[start:].encode("utf-16-le")[:at["character"] * 2].decode("utf-16-le"))


def ranges(text, word):
    return [{"start": position(text, m.start()), "end": position(text, m.end())} for m in re.finditer(rf"\b{re.escape(word)}\b", text)]


def files():
    """The text of every file. The open ones count as the editor has them."""
    for path in sorted(glob.glob("**/*.fk", recursive=True)):
        uri = "file://" + quote(os.path.abspath(path))
        yield uri, texts[uri] if uri in texts else open(path, encoding="utf-8", newline="").read()


def word_at(params):
    text, at = texts[params["textDocument"]["uri"]], index(texts[params["textDocument"]["uri"]], params["position"])
    return next(m.group() for m in re.finditer(r"\w+", text) if m.start() <= at <= m.end())


def places(params): return [{"uri": uri, "range": r} for uri, text in files() for r in ranges(text, word_at(params))]


def answer(method, params):
    if method == "initialize":
        return {"capabilities": {"textDocumentSync": 2, "completionProvider": {"triggerCharacters": ["."]}, "renameProvider": True,
                                 **{f"{name}Provider": True for name in ("hover", "definition", "references", "documentFormatting")}}}
    if method == "textDocument/completion": return [{"label": word, "kind": 6} for word in sorted({w for _, text in files() for w in re.findall(r"\w{3,}", text)})]
    if method == "textDocument/hover": return {"contents": {"kind": "markdown", "value": f"「{word_at(params)}」の説明"}}
    if method == "textDocument/definition": return places(params)[:1]
    if method == "textDocument/references": return places(params)
    if method == "textDocument/rename": return {"changes": {uri: [{"range": r, "newText": params["newName"]} for r in found] for uri, text in files() if (found := ranges(text, word_at(params)))}}
    if method == "textDocument/formatting":
        text = texts[params["textDocument"]["uri"]]
        return [{"range": {"start": position(text, m.start()), "end": position(text, m.end())}, "newText": " "} for m in re.finditer(r"  +", text)]


def main():
    with open("server.pid", "w") as f: f.write(str(os.getpid()))
    while message := receive():
        method, params = message.get("method"), message.get("params")
        if method == "exit": return
        if method == "textDocument/didOpen": texts[params["textDocument"]["uri"]] = params["textDocument"]["text"]
        if method == "textDocument/didChange":
            uri = params["textDocument"]["uri"]
            for change in params["contentChanges"]:
                text, r = texts[uri], change["range"]
                texts[uri] = text[:index(text, r["start"])] + change["text"] + text[index(text, r["end"]):]
        if method in ("textDocument/didOpen", "textDocument/didChange"):
            uri = params["textDocument"]["uri"]
            send({"method": "textDocument/publishDiagnostics", "params": {"uri": uri, "diagnostics": [{"range": r, "severity": 1, "message": "よくない名前です"} for r in ranges(texts[uri], "bad")]}})
        if "id" in message and method: send({"id": message["id"], "result": answer(method, params)})


main()
