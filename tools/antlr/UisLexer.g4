lexer grammar UisLexer;

// UIS（Unity Input Script）词法 —— 行式输入编排 DSL（Docs/UISInputScript.md §3/§4）
// 设计要点：
// - 动词不做关键字（除 repeat）：未知动词由驱动层报"最近动词"建议，语法保持极小
// - IDENT 允许连字符（wait-until-active 是动词、路径段可含连字符），但不允许开头
// - 单位（f/ms/s）不是 token：duration = 数字 + 可选 IDENT，由驱动层校验单位合法性

REPEAT  : 'repeat' ;

NL      : [\r\n]+ ;
WS      : [ \t]+ -> skip ;
COMMENT : '//' ~[\r\n]* -> skip ;

ARROW   : '->' ;
LBRACE  : '{' ;
RBRACE  : '}' ;
AT      : '@' ;
PLUS    : '+' ;
MINUS   : '-' ;
COMMA   : ',' ;
SLASH   : '/' ;
QUEST   : '?' ;
BANG    : '!' ;

FLOAT   : [0-9]+ '.' [0-9]+ ;
INT     : [0-9]+ ;
// 冒号仅允许出现在中间：支持 scene:限定地址（scene:Foo/Bar 首段为一个 IDENT），
// 且不与任何既有 token/用法冲突（2026-09 寻址统一）
IDENT   : [a-zA-Z_] [a-zA-Z0-9_:-]* ;
STRING  : '"' ( '\\"' | '\\\\' | ~["\\\r\n] )* '"' ;
