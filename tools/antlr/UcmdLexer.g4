// ANTLR4 lexer grammar for the UCMD scripting language.
// See UcmdParser.g4 for the parser rules and overall design notes.
//
// String interpolation uses a lexer mode. Every '{' in default mode
// self-pushes DEFAULT_MODE and every '}' pops, so that an interpolation-hole
// closing brace lands the lexer back in InterpMode while ordinary blocks
// stay balanced (a stray '}' with an empty mode stack aborts tokenization,
// which the harness treats as a parse failure -- the legacy parser also
// rejects unbalanced '}').
lexer grammar UcmdLexer ;

@lexer::members {
    // Braces self-push/pop DEFAULT_MODE so interpolation holes nest correctly.
    // The depth guard keeps a stray '}' (unbalanced input) from throwing a
    // mode-stack underflow; it then surfaces as a normal syntax error, like
    // the legacy parser's "Unexpected token: RightBrace".
    private int _braceDepth;
    private void PushBrace() { _braceDepth++; PushMode(DEFAULT_MODE); }
    private void PopBrace() { if (_braceDepth > 0) { _braceDepth--; PopMode(); } }
}

// Keywords (must precede IDENTIFIER)
VAR        : 'var' ;
INT        : 'int' ;
FLOAT      : 'float' ;
STRING_KW  : 'string' ;
BOOL       : 'bool' ;
IF         : 'if' ;
ELSE       : 'else' ;
FOR        : 'for' ;
FOREACH    : 'foreach' ;
WHILE      : 'while' ;
DO         : 'do' ;
SWITCH     : 'switch' ;
CASE       : 'case' ;
NEW        : 'new' ;
IN         : 'in' ;
AS         : 'as' ;
BREAK      : 'break' ;
CONTINUE   : 'continue' ;
RETURN     : 'return' ;
VOID       : 'void' ;
FUNCTION   : 'function' ;
USING      : 'using' ;
TRY        : 'try' ;
CATCH      : 'catch' ;
FINALLY    : 'finally' ;
THROW      : 'throw' ;
DEFAULT    : 'default' ;
NAMEOF     : 'nameof' ;
TYPEOF      : 'typeof' ;
IS         : 'is' ;
BOOLEAN    : 'true' | 'false' ;
NULL       : 'null' ;

// Interpolated string opener: switches to InterpMode.
INTERP_START : '$"' -> pushMode(InterpMode) ;

// Operators (longest first for clarity; ANTLR maximal munch also applies)
QUESTION_QUESTION_EQUAL : '??=' ;
QUESTION_DOT            : '?.' ;
QUESTION_QUESTION       : '??' ;
PLUS_PLUS               : '++' ;
MINUS_MINUS             : '--' ;
PLUS_EQUAL              : '+=' ;
MINUS_EQUAL             : '-=' ;
STAR_EQUAL              : '*=' ;
SLASH_EQUAL             : '/=' ;
PERCENT_EQUAL           : '%=' ;
EQUAL_EQUAL             : '==' ;
BANG_EQUAL              : '!=' ;
LESS_EQUAL              : '<=' ;
GREATER_EQUAL           : '>=' ;
ARROW                   : '=>' ;   // lambda（2026-10）：单 token，与 '==' 不同尾字符，不与泛型 '>>' 收尾交互
AMP_AMP                 : '&&' ;
PIPE_PIPE               : '||' ;
// 位运算（2026-09 枚举支持批次）：| & ^ ~，C# 优先级见 UcmdParser.g4 表达式分层
AMP                     : '&' ;
PIPE                    : '|' ;
CARET                   : '^' ;
TILDE                   : '~' ;
EQUAL                   : '=' ;
LESS                    : '<' ;
GREATER                 : '>' ;
BANG                    : '!' ;
PLUS                    : '+' ;
MINUS                   : '-' ;
ASTERISK                : '*' ;
SLASH                   : '/' ;
PERCENT                 : '%' ;
QUESTION                : '?' ;

// Braces self-push/pop DEFAULT_MODE so interpolation holes nest correctly.
LPAREN   : '(' ;
RPAREN   : ')' ;
LBRACE   : '{' { PushBrace(); } ;
RBRACE   : '}' { PopBrace(); } ;
LBRACKET : '[' ;
RBRACKET : ']' ;
COMMA    : ',' ;
DOT      : '.' ;
SEMI     : ';' ;
COLON    : ':' ;

// Char literal: 'x', '\n', '\'' — ANTLR-only relaxation (the legacy lexer
// rejects '''). See RELAXATIONS.md.
// 2026-10 unicode batch: '\u00B0' also lexes (\uXXXX, exactly 4 hex digits —
// invalid hex still falls through to '\\' . and keeps the lenient behavior,
// e.g. '\u12G4x' fails CHAR just like before). \UXXXXXXXX is deliberately NOT
// a char alternative: it always yields a surrogate PAIR (two UTF-16 units)
// which cannot fit a single char — C# rejects it in char literals, so does
// UCMD (lex error, same as before).
CHAR : '\'' ( '\\u' HEX_DIGIT HEX_DIGIT HEX_DIGIT HEX_DIGIT | '\\' . | ~['\\\r\n] ) '\'' ;

fragment HEX_DIGIT : [0-9a-fA-F] ;

// Plain string: no raw newlines; tolerant of a missing closing quote
// (legacy emits a StringLiteral token for unterminated strings).
STRING : '"' ( '\\' . | ~["\\\r\n] )* '"'? ;

// Verbatim string (2026-11-19 DEF-8, run3f/h feedback): @"..." — no escape
// processing except "" for one quote, raw newlines allowed (C# semantics).
// The @ prefix cannot collide with IDENTIFIER (never starts with @) and must
// precede STRING only in token-set order; ANTLR disambiguates by first char.
VERBATIM_STRING : '@' '"' ( '""' | ~["] )* '"' ;

// Hex integer literal (2026-09 hex batch): 0xFF. Progression int -> long ->
// ulong handled in the AstBuilder (uint skipped: UCMD arithmetic only knows
// int/float/double, a uint literal would silently lose +/== support).
// Must precede NUMBER so '0x' wins over the leading '0'.
HEX_INTEGER : '0' [xX] [0-9a-fA-F]+ ;

// Number: legacy ScanNumber semantics -- fraction requires a digit after '.',
// exponent tolerates missing digits ('1e', '1e+' lex as numbers and fail later
// during literal conversion, like the legacy parser).
// Suffixes (2026-09 float-literal batch, C# alignment): f/F -> float,
// d/D -> double, none -> int (no '.') or double (has '.'/exponent).
NUMBER : [0-9]+ ('.' [0-9]+)? ([eE] [+-]? [0-9]*)? [fFdD]? ;

// Legacy uses char.IsLetter / char.IsLetterOrDigit (Unicode-aware).
IDENTIFIER : [\p{L}_] [\p{L}\p{Nd}\p{Nl}\p{No}_]* ;

LINE_COMMENT  : '//' ~[\r\n]* -> skip ;
BLOCK_COMMENT : '/*' .*? ('*/' | EOF) -> skip ;
WS            : [ \t\r\n]+ -> skip ;

// Any other character (e.g. '$') becomes an UNKNOWN token,
// mirroring the legacy lexer's TokenType.Unknown; the parser then rejects it.
UNKNOWN : . ;

// Interpolation mode. Text runs stop at '{' and '"'; '{{' is a separate token
// (the legacy lexer flushes the pending text segment at every '{', even the
// first half of a '{{' escape -- the AstBuilder reproduces that segmentation).
mode InterpMode ;
INTERP_ESC_LBRACE : '{{' ;
INTERP_TEXT       : ( '\\"' | ~[{"] )+ ;
INTERP_HOLE_START : '{' { PushBrace(); } -> type(LBRACE) ;
INTERP_END        : '"' -> popMode ;
