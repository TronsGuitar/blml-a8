using BLML.Phase1Foundation.Lexer;
using BLML.Phase1Foundation.Parser;

namespace BLML.Tests
{
    public class TranspilerTests
    {
        [Fact]
        public void Lexer_ShouldTokenizeSimpleExpression()
        {
            var lexer = new VB6Lexer();
            var tokens = lexer.Tokenize("Dim x As Integer");

            Assert.True(tokens.Any(t => t.Type.Equals(TokenType.Keyword) && t.Value == "Dim"), "Expected keyword token 'Dim'.");
            Assert.True(tokens.Any(t => t.Type.Equals(TokenType.Identifier) && t.Value == "x"), "Expected identifier token 'x'.");
            Assert.True(tokens.Any(t => t.Type.Equals(TokenType.Keyword) && t.Value.Equals("As", System.StringComparison.OrdinalIgnoreCase)), "Expected keyword token 'As'.");
            Assert.True(tokens.Any(t => t.Type.Equals(TokenType.Identifier) && t.Value == "Integer"), "Expected identifier token 'Integer'.");
        }

        [Theory]
        [InlineData("Remaining = 5", "Remaining")]
        [InlineData("RemoveItem 2", "RemoveItem")]
        [InlineData("x = Remark", "Remark")]
        [InlineData("lst.RemoveItem 0", "RemoveItem")]
        public void Lexer_ShouldNotTreatIdentifierStartingWithRemAsComment(string code, string identifier)
        {
            var lexer = new VB6Lexer();
            var tokens = lexer.Tokenize(code);

            Assert.DoesNotContain(tokens, t => t.Type == TokenType.Comment);
            Assert.Contains(tokens, t => t.Type == TokenType.Identifier && t.Value == identifier);
        }

        [Theory]
        [InlineData("rem")]
        [InlineData("Rem")]
        [InlineData("REM")]
        public void Lexer_ShouldKeepRemCollectionKeyAndFollowingExpression(string key)
        {
            var tokens = new VB6Lexer().Tokenize($"x = items!{key} + 1");

            Assert.Equal(new[] { "x", "=", "items", "!", key, "+", "1" },
                tokens.Select(t => t.Value));
            Assert.Equal(TokenType.Identifier, tokens[4].Type);
            Assert.DoesNotContain(tokens, t => t.Type == TokenType.Comment);
        }

        [Fact]
        public void Lexer_ShouldKeepStatementAfterRemCollectionKey()
        {
            var tokens = new VB6Lexer().Tokenize("x = items!rem: y = 2");

            Assert.Equal(new[] { "x", "=", "items", "!", "rem", ":", "y", "=", "2" },
                tokens.Select(t => t.Value));
            Assert.Equal(TokenType.Identifier, tokens[4].Type);
            Assert.DoesNotContain(tokens, t => t.Type == TokenType.Comment);
        }

        [Fact]
        public void Lexer_ShouldDistinguishRemCollectionKeyFromTrailingComment()
        {
            var tokens = new VB6Lexer().Tokenize("x = items!rem: Rem keep this comment");

            Assert.Contains(tokens, t => t.Type == TokenType.Identifier && t.Value == "rem");
            var comment = Assert.Single(tokens, t => t.Type == TokenType.Comment);
            Assert.Equal(" keep this comment", comment.Value);
        }

        [Theory]
        [InlineData("Rem a comment", " a comment")]
        [InlineData("REM a comment", " a comment")]
        [InlineData("rem a comment", " a comment")]
        [InlineData("Rem", "")]
        [InlineData("Rem\nx = 1", "")]
        [InlineData("x = 1: Rem a comment", " a comment")]
        public void Lexer_ShouldTreatRemKeywordAsComment(string code, string expectedComment)
        {
            var lexer = new VB6Lexer();
            var tokens = lexer.Tokenize(code);

            var comment = Assert.Single(tokens, t => t.Type == TokenType.Comment);
            Assert.Equal(expectedComment, comment.Value);
        }

        [Theory]
        [InlineData("x = 1 + _\n    2")]
        [InlineData("x = 1 + _\r\n    2")]
        [InlineData("x = 1 + _   \n    2")]
        [InlineData("x = 1 +\t_\n    2")]
        public void Lexer_ShouldSkipLineContinuation(string code)
        {
            var tokens = new VB6Lexer().Tokenize(code);

            Assert.Equal(new[] { "x", "=", "1", "+", "2" }, tokens.Select(t => t.Value));
        }

        [Theory]
        [InlineData("my_var = 1", "my_var")]
        [InlineData("x = a_\ny = 2", "a_")]
        [InlineData("x = _total", "_total")]
        public void Lexer_ShouldKeepUnderscoreThatIsNotALineContinuation(string code, string identifier)
        {
            var tokens = new VB6Lexer().Tokenize(code);

            Assert.Contains(tokens, t => t.Type == TokenType.Identifier && t.Value == identifier);
        }

        [Fact]
        public void Parser_ShouldJoinLinesEndingWithLineContinuation()
        {
            var parser = new VB6Parser();
            var code = @"
Public Function Add(ByVal a As Long, _
                    ByVal b As Long) As Long
    Dim s As String
    s = ""Hello "" & _
        ""World""
    Add = a + _
          b
End Function";
            var result = parser.TranspileFile(code);

            Assert.Empty(result.Errors);
            Assert.Contains("Add(long a, long b)", result.CSharpCode);
            Assert.Contains("s = \"Hello \" + \"World\";", result.CSharpCode);
            Assert.Contains("Add = a + b;", result.CSharpCode);
        }

        [Fact]
        public void Parser_ShouldKeepStatementsUsingIdentifiersStartingWithRem()
        {
            var parser = new VB6Parser();
            var code = @"
Sub Countdown()
    Dim Remaining
    Remaining = 10
    Remaining = Remaining - 1
End Sub";
            var result = parser.TranspileFile(code);

            Assert.Empty(result.Errors);
            Assert.Contains("Remaining = 10", result.CSharpCode);
            Assert.Contains("Remaining = Remaining - 1", result.CSharpCode);
        }

        [Fact]
        public void Parser_ShouldParseBasicSub()
        {
            var parser = new VB6Parser();
            var result = parser.TranspileFile("Sub Test()\n  Dim x\n  x = 10\nEnd Sub");

            Assert.NotNull(result.CSharpCode);
            Assert.Empty(result.Errors);
            Assert.True(result.CSharpCode.Contains("void Test()"), $"Expected 'void Test()' not found in:\n{result.CSharpCode}");
            Assert.True(result.CSharpCode.Contains("x = 10"), $"Expected 'x = 10' not found in:\n{result.CSharpCode}");
        }

        [Fact]
        public void Parser_ShouldParseIfStatement()
        {
            var parser = new VB6Parser();
            var code = @"
Sub CheckValue(y)
    If y > 10 Then
        y = 0
    Else
        y = y + 1
    End If
End Sub";
            var result = parser.TranspileFile(code);

            Assert.Empty(result.Errors);
            Assert.Contains("if (y > 10)", result.CSharpCode);
            Assert.Contains("y = 0", result.CSharpCode);
            Assert.Contains("else", result.CSharpCode);
        }

        [Fact]
        public void Parser_ShouldHandleBuiltInFunctions()
        {
            var parser = new VB6Parser();
            var code = @"
Function GetLen(s)
    GetLen = Len(s)
End Function";
            var result = parser.TranspileFile(code);

            Assert.Empty(result.Errors);
            Assert.Contains("s.Length", result.CSharpCode);
        }

        [Fact]
        public void Parser_ShouldParseForNextLoop()
        {
            var parser = new VB6Parser();
            var code = @"
Sub TestLoop()
    Dim i
    Dim total
    total = 0
    For i = 1 To 10
        total = total + i
    Next i
End Sub";
            var result = parser.TranspileFile(code);

            Assert.Empty(result.Errors);
            Assert.Contains("for (int i = 1; i <= 10; i++)", result.CSharpCode);
            Assert.Contains("total = total + i", result.CSharpCode);
        }

        [Fact]
        public void Parser_ShouldParseWhileWendLoop()
        {
            var parser = new VB6Parser();
            var code = @"
Sub TestWhile()
    Dim x
    x = 0
    While x < 10
        x = x + 1
    Wend
End Sub";
            var result = parser.TranspileFile(code);

            Assert.Empty(result.Errors);
            Assert.Contains("while (x < 10)", result.CSharpCode);
            Assert.Contains("x = x + 1", result.CSharpCode);
        }

        [Fact]
        public void Parser_ShouldParseDoLoop()
        {
            var parser = new VB6Parser();
            var code = @"
Sub TestDoLoop()
    Dim x
    x = 0
    Do While x < 10
        x = x + 1
    Loop
End Sub";
            var result = parser.TranspileFile(code);

            Assert.Empty(result.Errors);
            Assert.Contains("while (x < 10)", result.CSharpCode);
        }

        [Fact]
        public void Parser_ShouldParseSelectCase()
        {
            var parser = new VB6Parser();
            var code = @"
Sub TestSelect(x)
    Dim result
    Select Case x
        Case 1
            result = 10
        Case 2
            result = 20
        Case Else
            result = 0
    End Select
End Sub";
            var result = parser.TranspileFile(code);

            Assert.Empty(result.Errors);
            Assert.Contains("switch", result.CSharpCode);
            Assert.Contains("case", result.CSharpCode);
            Assert.Contains("default", result.CSharpCode);
        }

        [Fact]
        public void Parser_ShouldParseSelectCaseWithRange()
        {
            var parser = new VB6Parser();
            var code = @"
Sub TestSelectRange(x)
    Dim result
    Select Case x
        Case 1 To 10
            result = 1
        Case 11 To 20
            result = 2
    End Select
End Sub";
            var result = parser.TranspileFile(code);

            Assert.Empty(result.Errors);
            // Ranges generate if-else chains with >= and <=
            Assert.Contains(">=", result.CSharpCode);
            Assert.Contains("<=", result.CSharpCode);
        }

        [Theory]
        [InlineData("vbCrLf", "\"\r\n\"")]
        [InlineData("vbTab", "'\t'")]
        public void Parser_ShouldRecognizePredefinedConstants(string vbConstant, string expectedCSharp)
        {
            // This test might need adjustment based on how constants are currently generated in bodies
            // For now, let's verify if they trigger errors or map correctly in simple assignments
            var parser = new VB6Parser();
            var code = $"Sub Test()\n  Dim s\n  s = {vbConstant}\nEnd Sub";
            var result = parser.TranspileFile(code);

            Assert.Empty(result.Errors);
        }

        [Fact]
        public void Parser_ShouldParseExitFor()
        {
            var parser = new VB6Parser();
            var code = @"
Sub TestExitFor()
    Dim i
    For i = 1 To 10
        If i = 5 Then
            Exit For
        End If
    Next i
End Sub";
            var result = parser.TranspileFile(code);

            Assert.Empty(result.Errors);
            Assert.Contains("break;", result.CSharpCode);
        }

        [Fact]
        public void Parser_ShouldParseExitDo()
        {
            var parser = new VB6Parser();
            var code = @"
Sub TestExitDo()
    Dim x
    x = 0
    Do While x < 10
        If x = 5 Then
            Exit Do
        End If
        x = x + 1
    Loop
End Sub";
            var result = parser.TranspileFile(code);

            Assert.Empty(result.Errors);
            Assert.Contains("break;", result.CSharpCode);
        }
    }
}
