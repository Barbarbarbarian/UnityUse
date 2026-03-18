using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Ast;
namespace UnityUse.Editor.Tests {
	public class LexerTests {
		private readonly TestHelper _testHelper = new TestHelper();
#region Lexer Tests

        [Test]
        public void Lexer_Tokenizes_Numbers()
        {
            var lexer = new Lexer("42 3.14 2.5f");
            var tokens = lexer.Tokenize();

            Assert.AreEqual(4, tokens.Count); // 3 numbers + EOF
            Assert.AreEqual(TokenType.Number, tokens[0].Type);
            Assert.AreEqual("42", tokens[0].Value);

            Assert.AreEqual(TokenType.Number, tokens[1].Type);
            Assert.AreEqual("3.14", tokens[1].Value);

            Assert.AreEqual(TokenType.Number, tokens[2].Type);
            Assert.AreEqual("2.5f", tokens[2].Value);
        }

        [Test]
        public void Lexer_Tokenizes_Scientific_Notation()
        {
            var lexer = new Lexer("1e10 2.5E+3");
            var tokens = lexer.Tokenize();

            Assert.AreEqual(3, tokens.Count); // 2 numbers + EOF
            Assert.AreEqual(TokenType.Number, tokens[0].Type);
            Assert.AreEqual("1e10", tokens[0].Value);

            Assert.AreEqual(TokenType.Number, tokens[1].Type);
            Assert.AreEqual("2.5E+3", tokens[1].Value);
        }

        [Test]
        public void Lexer_Tokenizes_Strings()
        {
            var lexer = new Lexer("\"hello\" \"world\\n\"");
            var tokens = lexer.Tokenize();

            Assert.AreEqual(3, tokens.Count);
            Assert.AreEqual(TokenType.StringLiteral, tokens[0].Type);
            Assert.AreEqual("hello", tokens[0].Value);

            Assert.AreEqual(TokenType.StringLiteral, tokens[1].Type);
            Assert.AreEqual("world\n", tokens[1].Value);
        }

        [Test]
        public void Lexer_Tokenizes_Operators()
        {
            var lexer = new Lexer("+ - * / == != <= >= && || ++ -- ?");
            var tokens = lexer.Tokenize();

            Assert.AreEqual(TokenType.Plus, tokens[0].Type);
            Assert.AreEqual(TokenType.Minus, tokens[1].Type);
            Assert.AreEqual(TokenType.Asterisk, tokens[2].Type);
            Assert.AreEqual(TokenType.Slash, tokens[3].Type);
            Assert.AreEqual(TokenType.EqualEqual, tokens[4].Type);
            Assert.AreEqual(TokenType.BangEqual, tokens[5].Type);
            Assert.AreEqual(TokenType.LessEqual, tokens[6].Type);
            Assert.AreEqual(TokenType.GreaterEqual, tokens[7].Type);
            Assert.AreEqual(TokenType.AmpersandAmpersand, tokens[8].Type);
            Assert.AreEqual(TokenType.PipePipe, tokens[9].Type);
            Assert.AreEqual(TokenType.PlusPlus, tokens[10].Type);
            Assert.AreEqual(TokenType.MinusMinus, tokens[11].Type);
            Assert.AreEqual(TokenType.Question, tokens[12].Type);
        }

        [Test]
        public void Lexer_Tokenizes_Keywords()
        {
            var lexer = new Lexer("var if else for foreach while in true false null new as");
            var tokens = lexer.Tokenize();

            Assert.AreEqual(TokenType.Var, tokens[0].Type);
            Assert.AreEqual(TokenType.If, tokens[1].Type);
            Assert.AreEqual(TokenType.Else, tokens[2].Type);
            Assert.AreEqual(TokenType.For, tokens[3].Type);
            Assert.AreEqual(TokenType.Foreach, tokens[4].Type);
            Assert.AreEqual(TokenType.While, tokens[5].Type);
            Assert.AreEqual(TokenType.In, tokens[6].Type);
            Assert.AreEqual(TokenType.Boolean, tokens[7].Type);
            Assert.AreEqual(TokenType.Boolean, tokens[8].Type);
            Assert.AreEqual(TokenType.Null, tokens[9].Type);
            Assert.AreEqual(TokenType.New, tokens[10].Type);
            Assert.AreEqual(TokenType.As, tokens[11].Type);
        }

        [Test]
        public void Lexer_Skips_Comments()
        {
            var lexer = new Lexer("x // comment\ny /* block */ z");
            var tokens = lexer.Tokenize();

            Assert.AreEqual(4, tokens.Count); // x, y, z, EOF
            Assert.AreEqual("x", tokens[0].Value);
            Assert.AreEqual("y", tokens[1].Value);
            Assert.AreEqual("z", tokens[2].Value);
        }

        #endregion

	}
}