using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CsTtt.Lsp;

namespace CsTtt.Tests.Lsp;

[TestClass]
public class JsonRpcTests
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>A connection whose other end is the test.</summary>
    sealed class Wire
    {
        readonly Pipe _toClient = new(), _fromClient = new();

        public Wire()
        {
            Rpc = new JsonRpc(_toClient.Reader.AsStream(), _fromClient.Writer.AsStream())
            {
                OnRequest = (method, parameters) => method == "add" ? parameters.GetProperty("a").GetInt32() + 1 : throw new RpcException(RpcException.MethodNotFound, method),
                OnNotification = (method, _) => { lock (Notified) Notified.Add(method); },
            };
            Ended = Rpc.RunAsync();
        }

        public JsonRpc Rpc { get; }
        public Task<IOException> Ended { get; }
        public List<string> Notified { get; } = [];

        public static byte[] Framed(string json) => [.. Encoding.ASCII.GetBytes($"Content-Length: {Encoding.UTF8.GetByteCount(json)}\r\n\r\n"), .. Encoding.UTF8.GetBytes(json)];
        public async Task Send(byte[] bytes) => await _toClient.Writer.WriteAsync(bytes);
        public Task Send(string json) => Send(Framed(json));
        public void Close() => _toClient.Writer.Complete();

        public async Task<JsonNode> Receive()
        {
            var output = _fromClient.Reader.AsStream(leaveOpen: true);
            var header = "";
            while (!header.EndsWith("\r\n\r\n")) header += (char)output.ReadByte();
            var body = new byte[int.Parse(header["Content-Length: ".Length..])];
            await output.ReadExactlyAsync(body);
            return JsonNode.Parse(body)!;
        }
    }

    static string Answer(JsonNode request, string result) => $$"""{"jsonrpc":"2.0","id":{{request["id"]}},"result":{{result}}}""";
    static string Error(JsonNode request, int code, string message) => $$$"""{"id":{{{request["id"]}}},"error":{"code":{{{code}}},"message":"{{{message}}}"}}""";

    [TestMethod]
    public async Task Answers_find_their_requests_in_any_order_and_any_split()
    {
        var wire = new Wire();
        var first = wire.Rpc.RequestAsync("a", new JsonObject { ["text"] = "日本語𠮟" }, r => r.GetString(), Patience);
        var second = wire.Rpc.RequestAsync("b", null, r => r.GetInt32(), Patience);
        var (a, b) = (await wire.Receive(), await wire.Receive());
        Assert.AreEqual("日本語𠮟", (string?)a["params"]!["text"]);
        Assert.AreEqual("b", (string?)b["method"]);
        byte[] both = [.. Wire.Framed(Answer(b, "2")), .. Wire.Framed("""{"method":"hello"}"""), .. Wire.Framed(Answer(a, "\"答え\""))];
        foreach (var part in both) await wire.Send([part]);
        Assert.AreEqual("答え", await first);
        Assert.AreEqual(2, await second);
        CollectionAssert.AreEqual(new[] { "hello" }, wire.Notified);
    }

    [TestMethod]
    public async Task Requests_of_the_other_side_get_a_result_or_an_error()
    {
        var wire = new Wire();
        await wire.Send("""{"id":"x","method":"add","params":{"a":1}}""");
        await wire.Send("""{"id":7,"method":"unknown"}""");
        await wire.Send("""{"id":8,"method":"add","params":{"a":"no number"}}""");
        var (good, unknown, wrong) = (await wire.Receive(), await wire.Receive(), await wire.Receive());
        Assert.AreEqual("x", (string?)good["id"]);
        Assert.AreEqual(2, (int?)good["result"]);
        Assert.AreEqual(RpcException.MethodNotFound, (int?)unknown["error"]!["code"]);
        Assert.AreEqual(RpcException.InvalidParams, (int?)wrong["error"]!["code"]);
    }

    [TestMethod]
    public async Task Errors_and_unreadable_answers_fail_only_their_request()
    {
        var wire = new Wire();
        var refused = wire.Rpc.RequestAsync("a", null, r => r.GetInt32(), Patience);
        var unreadable = wire.Rpc.RequestAsync("b", null, r => r.GetProperty("x").GetInt32(), Patience);
        var outdated = wire.Rpc.RequestAsync("c", null, r => r.GetInt32(), Patience);
        await wire.Send(Error(await wire.Receive(), 1, "だめです"));
        await wire.Send(Answer(await wire.Receive(), "[]"));
        await wire.Send(Error(await wire.Receive(), -32801, "content modified"));
        Assert.AreEqual("だめです", (await Assert.ThrowsExactlyAsync<RpcException>(() => refused)).Message);
        await Assert.ThrowsExactlyAsync<IOException>(() => unreadable);
        await Assert.ThrowsAsync<OperationCanceledException>(() => outdated);
        Assert.IsFalse(wire.Ended.IsCompleted);
    }

    [TestMethod]
    public async Task A_request_ends_without_an_answer()
    {
        var wire = new Wire();
        await Assert.ThrowsExactlyAsync<IOException>(() => wire.Rpc.RequestAsync("a", null, r => 0, TimeSpan.FromMilliseconds(20)));
        var asked = await wire.Receive();
        var given_up = await wire.Receive();
        Assert.AreEqual("$/cancelRequest", (string?)given_up["method"]);
        Assert.AreEqual((int?)asked["id"], (int?)given_up["params"]!["id"]);
        await wire.Send(Answer(asked, "1"));

        var pending = wire.Rpc.RequestAsync("b", null, r => 0, Patience);
        wire.Close();
        await Assert.ThrowsExactlyAsync<IOException>(() => pending);
        await Assert.ThrowsExactlyAsync<IOException>(() => wire.Rpc.RequestAsync("c", null, r => 0, Patience));
    }

    [TestMethod]
    [DataRow("npm warn: something\n")]
    [DataRow("Content-Length: 99999999999\r\n\r\n")]
    [DataRow("Content-Length: 2000000000\r\n\r\n")]
    [DataRow("Content-Length: -1\r\n\r\n")]
    [DataRow("Content-Type: x\r\n\r\n")]
    [DataRow("Content-Length: 2\r\n\r\n{]")]
    [DataRow("Content-Length: 1\r\n\r\n1")]
    public async Task Garbage_ends_the_connection(string garbage)
    {
        var wire = new Wire();
        var pending = wire.Rpc.RequestAsync("a", null, r => 0, Patience);
        await wire.Send(Encoding.UTF8.GetBytes(garbage));
        Assert.Contains("読めません", (await wire.Ended.WaitAsync(Patience)).Message);
        await Assert.ThrowsExactlyAsync<IOException>(() => pending);
    }

    [TestMethod]
    public async Task An_endless_header_and_a_cut_message_end_the_connection()
    {
        var endless = new Wire();
        await endless.Send(Encoding.ASCII.GetBytes("Content-Length: 1" + new string('0', 5000)));
        Assert.Contains("読めません", (await endless.Ended.WaitAsync(Patience)).Message);
        var cut = new Wire();
        await cut.Send(Encoding.ASCII.GetBytes("Content-Length: 10\r\n\r\n{"));
        cut.Close();
        Assert.Contains("読めません", (await cut.Ended.WaitAsync(Patience)).Message);
    }

    [TestMethod]
    public async Task Messages_keep_their_order()
    {
        var wire = new Wire();
        for (var i = 0; i < 200; i++) wire.Rpc.Notify("n", new JsonObject { ["i"] = i });
        for (var i = 0; i < 200; i++) Assert.AreEqual(i, (int?)(await wire.Receive())["params"]!["i"]);
    }
}
