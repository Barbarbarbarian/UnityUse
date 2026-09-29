parser grammar UisParser;

options { tokenVocab=UisLexer; }

// UIS 语法 —— 语法管"形态"（目标/坐标/时长/块结构），动词与参数组合的语义归驱动层
// （UisDriver）校验并给出修复建议。行式语句以 NL 分隔；repeat 是唯一的块级构造。

script
    : program EOF
    ;

program
    : item*
    ;

item
    : NL
    | statement
    ;

statement
    : actionStmt
    | repeatStmt
    ;

// 动词 + 可选严重度修饰符（? 降档 / ! 升档）+ 参数序列
actionStmt
    : verb=IDENT modifier? arg*
    ;

// repeat N <单语句>（同一行） 或 repeat N { 多语句块 }
repeatStmt
    : REPEAT count=INT modifier? ( block | actionStmt )
    ;

block
    : LBRACE program RBRACE
    ;

modifier
    : QUEST
    | BANG
    ;

arg
    : STRING                          # stringArg
    | duration                        # durationArg
    | coordinate                      # coordArg
    | pathExpr                        # pathArg
    | path                            # barePathArg
    | s=sign n=number                 # signedNumArg   // scroll ±N 等：必带符号的单数值（无逗号，与 offset/coordinate 区分；无符号数仍走 durationArg）
    | IDENT                           # identArg
    | ARROW                           # arrowArg
    ;

// @path [±dx,±dy] —— @ 是显式糖；裸 path（多段，含 SLASH）与单 IDENT 参数由驱动层按动词语境解释
pathExpr
    : AT p=path offset?
    ;

// 裸路径至少两段（单段词无法与按钮名/键名等 IDENT 参数区分，交给驱动层）；
// 前导斜杠可选（get_object 的 path 字段复制即用；带斜杠时单段也可，无歧义）
path
    : seg SLASH seg (SLASH seg)*
    | SLASH seg (SLASH seg)*
    ;

seg
    : IDENT
    | INT
    | REPEAT
    ;

offset
    : sx=sign? a=number COMMA sy=sign? b=number
    ;

coordinate
    : sx=sign? a=number COMMA sy=sign? b=number
    ;

duration
    : number unit=IDENT?
    ;

number
    : INT
    | FLOAT
    ;

sign
    : PLUS
    | MINUS
    ;
