using Tue.App;

namespace Tue.Lsp;

/// <summary>How a list shows what a <see cref="CompletionItem"/> is. ttt groups the kinds of the protocol like this.</summary>
static class CompletionLook
{
    static readonly string[] Names =
    [
        "", "テキスト", "メソッド", "関数", "コンストラクター", "フィールド", "変数", "クラス", "インターフェイス", "モジュール", "プロパティ", "単位", "値", "列挙型",
        "キーワード", "スニペット", "色", "ファイル", "参照", "フォルダ", "列挙値", "定数", "構造体", "イベント", "演算子", "型引数",
    ];

    public static string NameOf(this CompletionKind kind) => Names[(int)kind];

    public static (Icon Icon, Tone Color) LookOf(this CompletionKind kind) => kind switch
    {
        CompletionKind.Function or CompletionKind.Constructor => (Icons.Function, Palette.SyntaxFunction),
        CompletionKind.Method => (Icons.Function, Palette.SyntaxBuiltin),
        CompletionKind.Constant or CompletionKind.EnumMember => (Icons.Constant, Palette.SyntaxNumber),
        CompletionKind.Class or CompletionKind.Interface or CompletionKind.Struct or CompletionKind.Enum or CompletionKind.TypeParameter => (Icons.Class, Palette.SyntaxType),
        CompletionKind.Field or CompletionKind.Property => (Icons.Field, Palette.SyntaxTag),
        CompletionKind.Keyword => (Icons.Keyword, Palette.SyntaxKeyword),
        CompletionKind.Snippet => (Icons.Snippet, Palette.SyntaxString),
        CompletionKind.Module => (Icons.Module, Palette.SyntaxComment),
        _ => (Icons.Variable, Palette.SyntaxVariable),
    };
}
