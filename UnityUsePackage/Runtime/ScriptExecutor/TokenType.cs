using System;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// Token 类型枚举
    /// </summary>
    public enum TokenType
    {
        // 标识符和字面量
        Identifier,     // 变量名、类型名、方法名
        Number,         // 整数或浮点数
        StringLiteral,  // 字符串字面量 "..."
        InterpolatedString, // 插值字符串 $"..."
        InterpolatedStringEnd, // 插值字符串结束标记（内部使用）
        Boolean,        // true, false
        Null,           // null

        // 关键字
        Var,            // var
        Int,            // int
        Float,          // float
        StringKeyword,  // string (类型关键字)
        Bool,           // bool
        If,             // if
        Else,           // else
        For,            // for
        Foreach,        // foreach
        While,          // while
        New,            // new
        In,             // in (foreach)
        As,             // as (类型转换)
        Break,          // break
        Continue,       // continue
        Return,         // return
        Void,           // void
        Function,       // function
        Using,          // using

        // 运算符
        Plus,           // +
        Minus,          // -
        PlusPlus,       // ++
        MinusMinus,     // --
        Asterisk,       // *
        Slash,          // /
        Percent,        // %
        PlusEqual,      // +=
        MinusEqual,     // -=
        StarEqual,      // *=
        SlashEqual,     // /=
        PercentEqual,   // %=
        Equal,          // =
        EqualEqual,     // ==
        BangEqual,      // !=
        Less,           // <
        LessEqual,      // <=
        Greater,        // >
        GreaterEqual,   // >=
        Bang,           // !
        AmpersandAmpersand,  // &&
        PipePipe,       // ||
        Ampersand,      // & (位与 / bool 非短路逻辑与)
        Pipe,           // | (位或 / bool 非短路逻辑或)
        Caret,          // ^ (位异或 / bool 逻辑异或)
        Tilde,          // ~ (按位取反)
        ShiftLeft,      // << (左移，2026-10)
        ShiftRight,     // >> (右移，2026-10)

        // 分隔符
        LeftParen,      // (
        RightParen,     // )
        LeftBrace,      // {
        RightBrace,     // }
        LeftBracket,    // [
        RightBracket,   // ]
        Comma,          // ,
        Dot,            // .
        Semicolon,      // ;
        Colon,          // :
        Question,       // ?
        QuestionDot,            // ?.
        QuestionQuestion,       // ??
        QuestionQuestionEqual,  // ??=

        // 特殊
        NumberLiteral,  // 数字字面量（内部使用）
        EOF,            // 文件结束
        Unknown         // 未知字符
    }

    /// <summary>
    /// 关键字映射
    /// </summary>
    internal static class Keywords
    {
        private static readonly System.Collections.Generic.Dictionary<string, TokenType> _keywords =
            new System.Collections.Generic.Dictionary<string, TokenType>(StringComparer.Ordinal)
            {
                { "var", TokenType.Var },
                { "int", TokenType.Int },
                { "float", TokenType.Float },
                { "string", TokenType.StringKeyword },
                { "bool", TokenType.Bool },
                { "if", TokenType.If },
                { "else", TokenType.Else },
                { "for", TokenType.For },
                { "foreach", TokenType.Foreach },
                { "while", TokenType.While },
                { "new", TokenType.New },
                { "in", TokenType.In },
                { "as", TokenType.As },
                { "break", TokenType.Break },
                { "continue", TokenType.Continue },
                { "return", TokenType.Return },
                { "void", TokenType.Void },
                { "function", TokenType.Function },
                { "using", TokenType.Using },
                { "true", TokenType.Boolean },
                { "false", TokenType.Boolean },
                { "null", TokenType.Null }
            };

        public static bool TryGetKeyword(string text, out TokenType type)
        {
            return _keywords.TryGetValue(text, out type);
        }

        public static bool IsKeyword(string text)
        {
            return _keywords.ContainsKey(text);
        }
    }
}
