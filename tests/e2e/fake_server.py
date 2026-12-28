"""A small language server for check_lsp.py. It knows every word in the .fk files of the folder, says that the word "bad" is an error and turns it into "good". What stands behind "def" is a symbol."""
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
                                 "signatureHelpProvider": {"triggerCharacters": ["(", ","]}, "executeCommandProvider": {"commands": ["fix"]},
                                 **{f"{name}Provider": True for name in ("hover", "definition", "references", "documentFormatting", "documentSymbol", "codeAction")}}}
    if method == "textDocument/completion": return [{"label": word, "kind": 6} for word in sorted({w for _, text in files() for w in re.findall(r"\w{3,}", text)})]
    if method == "textDocument/hover": return {"contents": {"kind": "markdown", "value": f"「{word_at(params)}」の説明"}}
    if method == "textDocument/definition": return places(params)[:1]
    if method == "textDocument/references": return places(params)
    if method == "textDocument/rename": return {"changes": {uri: [{"range": r, "newText": params["newName"]} for r in found] for uri, text in files() if (found := ranges(text, word_at(params)))}}
    if method == "textDocument/documentSymbol":
        text = texts[params["textDocument"]["uri"]]
        return [{"name": m.group(1), "kind": 12, "range": r, "selectionRange": r} for m in re.finditer(r"def (\w+)", text) for r in [{"start": position(text, m.start(1)), "end": position(text, m.end(1))}]]
    if method == "textDocument/signatureHelp":
        text = texts[params["textDocument"]["uri"]]
        before = text[:index(text, params["position"])]
        call = re.search(r"(\w+)\(([^()]*)$", before)
        return call and {"signatures": [{"label": f"{call.group(1)}(値, 幅)", "parameters": [{"label": "値"}, {"label": "幅"}]}], "activeParameter": call.group(2).count(",")}
    if method == "textDocument/codeAction": return [{"title": "good に直す", "command": {"title": "", "command": "fix", "arguments": [params["textDocument"]["uri"], problem["range"]]}} for problem in params["context"]["diagnostics"]]
    if method == "workspace/executeCommand":
        uri, r = params["arguments"]
        send({"id": "edit", "method": "workspace/applyEdit", "params": {"edit": {"changes": {uri: [{"range": r, "newText": "good"}]}}}})
        while (reply := receive()).get("id") != "edit": handle(reply)
        assert reply["result"]["applied"]
    if method == "textDocument/formatting":
        text = texts[params["textDocument"]["uri"]]
        return [{"range": {"start": position(text, m.start()), "end": position(text, m.end())}, "newText": " "} for m in re.finditer(r"  +", text)]


def handle(message):
    method, params = message.get("method"), message.get("params")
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


def main():
    with open("server.pid", "w") as f: f.write(str(os.getpid()))
    with open("server.pids", "a") as f: f.write(f"{os.getpid()}\n")
    while message := receive():
        if message.get("method") == "exit": return
        handle(message)


main()
