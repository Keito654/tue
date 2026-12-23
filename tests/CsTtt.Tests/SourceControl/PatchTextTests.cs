using CsTtt.Git;
using static CsTtt.Tests.TestApp;

namespace CsTtt.Tests.SourceControl;

[TestClass]
public class PatchTextTests
{
    [TestMethod]
    public void Every_file_of_a_patch_is_read_in_its_own_encoding()
    {
        byte[] patch =
        [
            .. "commit 1\n\n    件名\n\ndiff --git a/表.txt b/表.txt\n--- a/表.txt\n+++ b/表.txt\n@@ -1 +1 @@ "u8, .. Sjis("関数"), 0x95, .. "\n"u8, .. Sjis("-表示\n+能力\n"),
            .. "diff --git a/b.txt b/b.txt\n@@ -1 +1 @@\n-日本\n+日本語\n"u8,
            .. "diff --git a/c.txt b/c.txt\n@@ -1,2 +1,2 @@\n same\n"u8, .. Sjis("-変換前\n"), .. "+変換後\n"u8,
        ];
        Assert.AreEqual("commit 1\n\n    件名\n\ndiff --git a/表.txt b/表.txt\n--- a/表.txt\n+++ b/表.txt\n@@ -1 +1 @@ 関数・\n-表示\n+能力\n"
            + "diff --git a/b.txt b/b.txt\n@@ -1 +1 @@\n-日本\n+日本語\n"
            + "diff --git a/c.txt b/c.txt\n@@ -1,2 +1,2 @@\n same\n-変換前\n+変換後\n", PatchText.Decode(patch));
    }
}
