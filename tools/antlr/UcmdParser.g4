// ANTLR4 parser grammar for the UCMD scripting language.
//
// Ground truth is the legacy hand-written frontend:
//   UnityUsePackage/Runtime/ScriptExecutor/Lexer.cs
//   UnityUsePackage/Runtime/ScriptExecutor/Parser*.cs
// (Docs/ScriptGrammar.md is known to be outdated in places; where it disagrees
//  with the legacy implementation, the implementation wins.)
//
// Design notes:
//  - Expression precedence is encoded as a layered rule hierarchy mirroring the
//    legacy recursive-descent structure exactly (assignment -> ternary -> ?? ->
//    || -> && -> as -> equality -> comparison -> additive -> multiplicative ->
//    unary -> postfix -> primary), rather than betting on ANTLR's left-recursion
//    precedence semantics.
//  - Cast vs. parenthesized expression is resolved by ALL(*): the cast
//    alternative is listed before the postfix/primary path, matching the
//    legacy "try cast first, backtrack" strategy.
//  - Semantic predicates replicate legacy statement-dispatch heuristics:
//      * block vs. object-literal-start detection (IsObjectLiteralAhead)
//      * type-keyword statement commit (IsNonDottedTypeKeywordAhead)
//      * for-header var/int/float commit (IsForVarKeywordAhead)
//      * generic type-reference vs. comparison (GenericTypeRefFollows)
parser grammar UcmdParser ;

options { tokenVocab = UcmdLexer ; }

@parser::members {
    // Legacy StatementParser.IsObjectLiteralStart: at statement level a '{' is
    // treated as (unparseable) object literal when followed by '}', or by
    // string/identifier + ':'. Otherwise it is a block.
    private bool IsObjectLiteralAhead()
    {
        var t1 = TokenStream.LT(2);
        if (t1 == null) return false;
        if (t1.Type == RBRACE) return true;
        if (t1.Type == STRING || t1.Type == IDENTIFIER)
        {
            var t2 = TokenStream.LT(3);
            return t2 != null && t2.Type == COLON;
        }
        return false;
    }

    // Legacy: a statement starting with int/float/string/bool commits to a
    // variable declaration unless the next token is '.', in which case it is a
    // static-member-access expression statement (IsTypeKeywordStaticAccess).
    private bool IsNonDottedTypeKeywordAhead()
    {
        int la = TokenStream.LA(1);
        if (la != INT && la != FLOAT && la != STRING_KW && la != BOOL) return false;
        return TokenStream.LA(2) != DOT;
    }

    // NU-113（2026-12）：for 初始化声明的路由守卫，取代旧的 IsForVarKeywordAhead
    //（只认 VAR/INT/FLOAT——long/byte/自定义类型全落表达式备选再炸 Unexpected token）。
    // 声明形态 = declaredVarType + 声明符 + ('='|';')。与 IsVarDeclTypeAhead 的差异：
    // for 头没有 explicitTypeDeclaration 竞争规则，两段式（Foo f = ...）也要认；
    // 泛型扫描的实参内白名单（类型形态 token）把比较表达式（a < b && c > d）挡在表达式路由。
    private bool IsForVarDeclAhead()
    {
        int la = TokenStream.LA(1);
        if (la == VAR || la == INT || la == FLOAT || la == STRING_KW || la == BOOL) return true;
        if (la != IDENTIFIER) return false;

        // 点分前缀（System.String s = ...）
        int k = 2;
        while (TokenStream.LA(k) == DOT && TokenStream.LA(k + 1) == IDENTIFIER) k += 2;

        // 数组后缀：TYPE ('[' ']')*
        while (TokenStream.LA(k) == LBRACKET && TokenStream.LA(k + 1) == RBRACKET) k += 2;

        // 泛型实参：'<' 平衡扫描 '>'；实参内只容忍类型形态 token
        if (TokenStream.LA(k) == LESS)
        {
            int depth = 0;
            bool closed = false;
            for (int j = k; j < k + 200; j++)
            {
                int t = TokenStream.LA(j);
                if (t == TokenConstants.EOF) return false;
                if (t == LESS) { depth++; continue; }
                if (t == GREATER)
                {
                    depth--;
                    if (depth == 0) { k = j + 1; closed = true; break; }
                    continue;
                }
                if (t != IDENTIFIER && t != INT && t != FLOAT && t != STRING_KW && t != BOOL && t != COMMA && t != DOT)
                    return false;
            }
            if (!closed) return false;
            // 泛型后再跟数组后缀的罕见形态（List<int>[] xs）按同规则吃掉
            while (TokenStream.LA(k) == LBRACKET && TokenStream.LA(k + 1) == RBRACKET) k += 2;
        }

        // 声明符 + ('='|';')——';' 即 forInit 分隔符本身（forVarDecl 消费它）
        return TokenStream.LA(k) == IDENTIFIER &&
               (TokenStream.LA(k + 1) == EQUAL || TokenStream.LA(k + 1) == SEMI);
    }

    // 访问/静态修饰词吸收（2026-10，"支持但不鼓励"）：public/private/protected/internal/static
    // 在函数与类型化声明位被解析并丢弃——顶层函数本就全局、无类模型，丢弃无语义损失，
    // 兼容 C# 肌肉记忆。const/readonly（NU-107，2026-12）同样吸收：LLM 写脚本常量的高频
    // 输出，吸收=按普通变量处理，不引入编译期常量/只读语义（与 static 同一口径）。
    // 语义/类模型词（async/virtual/override/abstract/partial/unsafe）刻意不吸收：
    // async 吸收等于静默改写意图（异步行为），类模型词暗示抄类成员代码。
    // 词本身保持合法标识符地位（var public = 5 不受影响）——仅位置吸收，不进关键字表
    private static readonly System.Collections.Generic.HashSet<string> AccessModifierTexts =
        new System.Collections.Generic.HashSet<string> { "public", "private", "protected", "internal", "static", "const", "readonly" };

    private bool IsAccessModifierAt(int k)
    {
        var t = TokenStream.LT(k);
        return t != null && t.Type == IDENTIFIER && AccessModifierTexts.Contains(t.Text);
    }

    /// when 子句判定（2026-10 类型模式批次）：当前 token 文本为 "when" 且后随不是 ':'
    /// ——`case Light when:` 的 when 是声明符（变量名），不是子句关键字
    /// switch 表达式臂的弃元模式（2026-10 T2）：'_' 后随 '=>'——文本谓词，
    /// `_` 在其余位置仍是合法标识符
    private bool IsDiscardPatternAhead()
    {
        var t = TokenStream.LT(1);
        return t != null && t.Type == IDENTIFIER && t.Text == "_" && TokenStream.LA(2) == ARROW;
    }

    private bool IsWhenTokenAt(int k)
    {
        var t = TokenStream.LT(k);
        return t != null && t.Type == IDENTIFIER && t.Text == "when" && TokenStream.LA(k + 1) != COLON;
    }

    /// 声明路由谓词的公共前导：跳过前导修饰词链，返回基于 1 的起始偏移
    /// （无修饰词时 off=0；LA 调用统一写作 TokenStream.LA(k + off)）
    private int DeclarationModifierOffset()
    {
        int s = 1;
        while (IsAccessModifierAt(s)) s++;
        return s - 1;
    }

    // Legacy StatementParser.IsFunctionDeclaration: only the exact 3-token
    // patterns (void|function|typeKeyword|Identifier) Identifier '(' commit to
    // a function declaration. 2026-10 batch 2: also `function <type> Name (`
    // (return type after the function keyword — high-frequency agent shape).
    // 2026-10 修饰词批次：先跳过前导修饰词（public static void Foo() 形态）
    // NU-13（2026-11-20）：返回类型全形态扫描。此前只认"单 token 类型 + 名 + ("三点式
    // ——点分（UnityEngine.Vector3 GetPos）与泛型（List<int> GetL）返回类型的函数声明
    // 在语句门卫就被拒，returnType 规则扩了也到不了。手法同 IsVarDeclTypeAhead：
    // 点分段跳过、泛型平衡尖括号，随后必须 IDENTIFIER LPAREN（声明符 + 参数表开头）。
    private bool IsFunctionDeclarationAhead()
    {
        int off = DeclarationModifierOffset();
        int t1 = TokenStream.LA(1 + off);

        // 无类型形态快路径（function Name(）——保持原有语义
        if (t1 == FUNCTION && TokenStream.LA(2 + off) == IDENTIFIER && TokenStream.LA(3 + off) == LPAREN)
            return true;

        int k = t1 == FUNCTION ? 2 : 1;
        if (!IsTypeStartToken(TokenStream.LA(k + off))) return false;
        k++;

        // 点分段 + 每段可选泛型实参：System.Collections.Generic.List<int>
        while (true)
        {
            if (TokenStream.LA(k + off) == LESS)
            {
                int depth = 1;
                bool closed = false;
                for (int j = k + 1; j < k + 200; j++)
                {
                    int t = TokenStream.LA(j + off);
                    if (t == TokenConstants.EOF) return false;
                    if (t == LESS) { depth++; continue; }
                    if (t == GREATER)
                    {
                        depth--;
                        if (depth == 0) { k = j + 1; closed = true; break; }
                        continue;
                    }
                    // 泛型实参顶层只允许类型形态 token；出现其他（a < b; 的 ';',
                    // 比较表达式的运算符等）即为表达式不是声明
                    if (depth == 1 && t != IDENTIFIER && t != INT && t != FLOAT &&
                        t != STRING_KW && t != BOOL && t != COMMA && t != DOT)
                        return false;
                }
                if (!closed) return false;
            }
            if (TokenStream.LA(k + off) == DOT && TokenStream.LA(k + 1 + off) == IDENTIFIER)
            {
                k += 2;
                continue;
            }
            break;
        }

        // 数组返回类型（2026-11 jagged 批次）：int[] Foo() / int[][] Grid(...)
        while (TokenStream.LA(k + off) == LBRACKET && TokenStream.LA(k + 1 + off) == RBRACKET)
            k += 2;

        return TokenStream.LA(k + off) == IDENTIFIER && TokenStream.LA(k + 1 + off) == LPAREN;
    }

    private static bool IsTypeStartToken(int t)
    {
        return t == VOID || t == INT || t == FLOAT || t == STRING_KW || t == BOOL || t == IDENTIFIER;
    }

    // Legacy StatementParser.IsExplicitTypeDeclaration: Identifier Identifier
    // followed by '=', ';', EOF, '}', or a statement keyword on a later line.
    // 2026-10 修饰词批次：先跳过前导修饰词（public GameObject go; 形态）
    private bool IsExplicitTypeDeclarationAhead()
    {
        int off = DeclarationModifierOffset();
        if (TokenStream.LA(1 + off) != IDENTIFIER || TokenStream.LA(2 + off) != IDENTIFIER) return false;
        var t3 = TokenStream.LT(3 + off);
        if (t3 == null) return false;
        if (t3.Type == EQUAL || t3.Type == SEMI || t3.Type == TokenConstants.EOF || t3.Type == RBRACE) return true;
        if (t3.Line != TokenStream.LT(2 + off).Line)
        {
            switch (t3.Type)
            {
                case VAR: case INT: case FLOAT: case STRING_KW: case BOOL:
                case IF: case FOR: case FOREACH: case WHILE:
                case BREAK: case CONTINUE: case RETURN: case IDENTIFIER:
                    return true;
            }
        }
        return false;
    }

    // varDeclaration 的类型形态守卫（2026-08 类型保真批次）：
    //  1) VAR / builtinType（含 int[] 等数组后缀形态）——原有 varTypeKeyword 语义；
    //  2) IDENTIFIER '[' ']' IDENTIFIER —— 数组类型声明（Foo[] arr）；
    //  3) IDENTIFIER '<' ...平衡的 '>'... '>' 后跟 IDENTIFIER —— 泛型变量声明（List<int> l）。
    // 形态 2/3 必须与比较表达式（a < b、x[y]）区分——条件里的方括号/尖括号后不会紧跟
    // IDENTIFIER-as-declarator + '='/';'。普通 IDENTIFIER IDENTIFIER 走原有 explicitTypeDeclaration。
    private bool IsVarDeclTypeAhead()
    {
        // 修饰词批次（2026-10）：先跳过前导修饰词（public int x = 5; 形态），
        // 后续所有 LA 以 off 为基准——k 的相对语义（点分前缀、悬垂声明符）不变
        int off = DeclarationModifierOffset();
        int la = TokenStream.LA(1 + off);
        if (la == VAR) return true;
        if (la == INT || la == FLOAT || la == STRING_KW || la == BOOL) return true;
        if (la != IDENTIFIER) return false;

        // 跳过点分前缀（System.String[] 的 .String 段）：定位末段之后的 token 位置 k
        int k = 2;
        while (TokenStream.LA(k + off) == DOT && TokenStream.LA(k + 1 + off) == IDENTIFIER)
            k += 2;

        // 纯点分声明（2026-10 放宽，SKILL Gotcha "top agent trap" 退役）：dotted 链后
        // 有悬垂声明符且以 ';'/'=' 收尾 —— TMPro.TMP_Text t; / TMPro.TMP_Text t = ...;。
        // 要求有点分前缀（k>2）：Button b; 两段式仍走 explicitTypeDeclaration，既有
        // 路由零漂移。表达式安全性是结构性的（无语义探测）：成员写 a.b.c = v 的 '='
        // 紧跟链尾、无悬垂标识符；裸成员表达式 a.b.c; 与链式调用 a.b.c(); 同理——
        // 三者都不匹配本形态，保持表达式路由
        if (k > 2 && TokenStream.LA(k + off) == IDENTIFIER &&
            (TokenStream.LA(k + 1 + off) == SEMI || TokenStream.LA(k + 1 + off) == EQUAL)) return true;

        // 数组声明：TYPE ('[' ']')* IDENTIFIER——多级跳对（2026-11 jagged 批次：int[][] grid;）。
        // k2 与 k 分离：数组形态不命中时，下方泛型分支仍从原 k 扫描
        int k2 = k;
        while (TokenStream.LA(k2 + off) == LBRACKET && TokenStream.LA(k2 + 1 + off) == RBRACKET)
            k2 += 2;
        if (k2 > k && TokenStream.LA(k2 + off) == IDENTIFIER) return true;

        // 泛型声明：TYPE '<' 平衡扫描 '>'，其后必须是 IDENTIFIER（声明符）
        if (TokenStream.LA(k + off) == LESS)
        {
            int depth = 0;
            for (int j = k; j < k + 200; j++)
            {
                int t = TokenStream.LA(j + off);
                if (t == TokenConstants.EOF) return false;
                if (t == LESS) depth++;
                else if (t == GREATER)
                {
                    depth--;
                    if (depth == 0)
                        return TokenStream.LA(j + 1 + off) == IDENTIFIER;
                }
                else if (depth == 0) return false; // 尖括号外出现其他 token——是表达式不是类型
            }
        }
        return false;
    }

    // Legacy ParseReturnStatement: a value expression is parsed whenever the
    // next token is not ';', '}' or EOF.
    private bool IsReturnBoundaryAhead()
    {
        int la = TokenStream.LA(2);
        return la == SEMI || la == RBRACE || la == TokenConstants.EOF;
    }

    // Legacy ParserHelpers.IsGenericTypeReference: identifier<T> only counts as
    // a generic type reference when '>' is followed by '.', '?.' or '['.
    // Evaluated with the input positioned right after the '>'.
    private bool GenericTypeRefFollows()
    {
        int la = TokenStream.LA(1);
        return la == DOT || la == QUESTION_DOT || la == LBRACKET;
    }
}

// ============================ Program ============================

program : statement* EOF ;

// ============================ Statements ============================

statement
    : { IsFunctionDeclarationAhead() }? functionDeclaration           # funcDeclStatement
    | { IsVarDeclTypeAhead() }? varDeclaration                        # varDeclStatement
    | { IsExplicitTypeDeclarationAhead() }? explicitTypeDeclaration             # explicitVarDeclStatement
    | usingStatement                                                  # usingStmt
    | ifStatement                                                     # ifStmt
    | forStatement                                                    # forStmt
    | foreachStatement                                                # foreachStmt
    | whileStatement                                                  # whileStmt
    | doStatement                                                     # doStmt
    | switchStatement                                                 # switchStmt
    | breakStatement                                                  # breakStmt
    | continueStatement                                               # continueStmt
    | returnStatement                                                 # returnStmt
    | tryStatement                                                    # tryStmt
    | throwStatement                                                  # throwStmt
    | { !IsObjectLiteralAhead() }? block                              # blockStmt
    | { !IsNonDottedTypeKeywordAhead() }? compoundAssignmentStatement # compoundAssignStmt
    | { !IsNonDottedTypeKeywordAhead() }? expressionStatement         # exprStmt
    ;

// STRICT SEMICOLONS (2026-10): every simple statement ends with ';' — the old
// SEMI? leniency on using/break/continue/return/throw (and the optional second
// for-header ';') is removed. Block-structured statements (if/while/for/
// foreach/function bodies bounded by '{}') are exempt, as in C#. Missing ';'
// gets a dedicated diagnosis in AntlrDriver (semicolon re-parse probe), which
// reports the exact line ends needing one instead of a recovery cascade.
usingStatement : USING dottedIdentifier SEMI                        # usingDirective
               | USING LPAREN usingResource RPAREN block            # usingResourceStmt
               ;

// using 资源语句（2026-10）：C# 编辑器惯用法底座（EditorGUI.ChangeCheckScope /
// EditorGUILayout.DisabledScope 等 IDisposable 块）。资源两种形态：局部声明（无分号，
// 括号内）或表达式。判别结构性干净：'using (' vs 指令 'using X;' 由 LA(2) 二分；
// 声明形态（类型+声明符并置）与表达式形态不相交。单资源声明（C# 多资源形态罕见，从简）
usingResource : usingVarDeclarators | expression ;
usingVarDeclarators : declarationModifiers? declaredVarType varDeclarator ;

// Legacy quirk: 'using A.;' is accepted (a trailing dot is silently consumed).
dottedIdentifier : IDENTIFIER (DOT IDENTIFIER)* DOT? ;

// 访问/静态修饰词（2026-10 吸收批次，"支持但不鼓励"）：仅五个语义为空的词，可叠加。
// 文本谓词兜底（语句路由谓词已先行跳过）；AstBuilder 丢弃，AST 不变。
// async/virtual/override/abstract/partial/unsafe 刻意不在此——语义词照常报错
declarationModifiers : declarationModifier+ ;
declarationModifier : { IsAccessModifierAt(1) }? IDENTIFIER ;

functionDeclaration : declarationModifiers? returnType IDENTIFIER LPAREN parameterList? RPAREN block ;

// 2026-10 批次二：`function <type> Name(...)`（返回类型在 function 关键字后，评测 agent
// 高频笔误形态）与既有三种单 token 形态并存；`function` 单独出现保持"无返回类型标注"。
// NU-13（2026-11-20，run3h-CLI S3）：返回类型位复用 parameterTypeName——此前点分
//（UnityEngine.Vector3 GetPos()）与泛型（List<int> GetL()）都不解析，裸短名是唯一
// 可用形态。parameterTypeName 自带 builtin/VOID/点分/泛型全形态；语句路由无需改——
// IsVarDeclTypeAhead 声称的 varDecl 备选在 '(' 处失配即被 ALL(*) 模拟丢弃，让位本规则。
returnType
    : parameterTypeName (LBRACKET RBRACKET)*
    | FUNCTION
    | FUNCTION parameterTypeName (LBRACKET RBRACKET)*
    ;

parameterList
    : typedParameter (COMMA typedParameter)*   # typedParameters
    | IDENTIFIER (COMMA IDENTIFIER)*           # untypedParameters
    ;

// 数组后缀（2026-11-19 DEF-11，run3h S4 实测）：函数参数可声明数组类型（int[] xs /
// List<int>[] matrix）。parameterTypeName 本身被 typeof/catch 共用不动，后缀挂在本层。
typedParameter : parameterTypeName (LBRACKET RBRACKET)* IDENTIFIER ;

// Legacy ParseParameterTypeName: type keyword (incl. void) or identifier,
// optional generic args, then dot-separated segments each optionally generic.
parameterTypeName
    : (builtinType | VOID | IDENTIFIER) genericParamArgs? (DOT IDENTIFIER genericParamArgs?)*
    ;

genericParamArgs : LESS genericParamArg (COMMA genericParamArg)* GREATER ;
genericParamArg : (builtinType | IDENTIFIER) (DOT IDENTIFIER)* genericParamArgs? ;

builtinType : INT | FLOAT | STRING_KW | BOOL ;

varDeclaration : declarationModifiers? declaredVarType varDeclarator (COMMA varDeclarator)* SEMI ;
// 类型保真（2026-08）：builtinType 数组形态（int[]）+ 原有 VAR/builtinType + 点分类型的
// 泛型/数组后缀形态（List<int>、Foo[]、System.String[]）。谓词 IsVarDeclTypeAhead 守卫。
declaredVarType : builtinType (LBRACKET RBRACKET)* | VAR | dottedTypeWithSuffix ;
dottedTypeWithSuffix : dottedIdentifier genericParamArgs? (LBRACKET RBRACKET)* ;
varTypeKeyword : VAR | builtinType ;
// C# array initializer shorthand（2026-09 LLM-feedback 批次）：T[] x = { e1, e2 };
// 仅当声明类型是数组形态时合法（AstBuilder 校验并给出定向报错——此前这种写法
// 直接 "Unexpected token: '{'"，对定位毫无帮助）。'{' 不能起始任何表达式，无二义。
varDeclarator : IDENTIFIER (EQUAL (arrayInitializerShorthand | expression))? ;
arrayInitializerShorthand : LBRACE expressionList? RBRACE ;

explicitTypeDeclaration : declarationModifiers? IDENTIFIER IDENTIFIER (EQUAL expression)? SEMI ;

ifStatement : IF LPAREN expression RPAREN controlFlowBody (ELSE controlFlowBody)? ;

// In control-flow bodies '{' is ALWAYS a block (legacy ParseControlFlowBody
// never applies the object-literal heuristic).
controlFlowBody : block | statement ;

// RELAXED (phase 2): the legacy parser had a bug where an expression for-initializer
// did NOT consume its trailing ';', shifting the remaining header parts one slot to
// the left (so 'for (i = 0; i < 10; i++)' was a parse error). The ANTLR parser fixes
// this: the expression initializer consumes its own ';' like forVarDecl does.
forStatement : FOR LPAREN forInit forCond forIter RPAREN controlFlowBody ;

forInit
    : forVarDecl                                                                   # forVarDeclInit
    | { !IsForVarDeclAhead() }? expression (compoundAssignOp expression)? SEMI  # forExprInit
    | SEMI                                                                         # forEmptyInit
    ;

// NU-113（2026-12）：循环变量声明与普通声明同一套类型语法（declaredVarType——点分/
// 泛型/数组后缀全形态），此前只认 VAR/INT/FLOAT。类型绑定走既有 TryBindToDeclaredType，
// for (long i = 0; ...) 产出真正的 long；不可解析类型照常在运行期报 type not found。
forVarDecl : declaredVarType IDENTIFIER (EQUAL expression)? SEMI ;

// Legacy quirk (REMOVED 2026-10, strict semicolons): the second header
// semicolon used to be optional. Now required, as in C#.
forCond : expression? SEMI ;

forIter : (expression (compoundAssignOp expression)?)? ;

compoundAssignOp
    : PLUS_EQUAL
    | MINUS_EQUAL
    | STAR_EQUAL
    | SLASH_EQUAL
    | PERCENT_EQUAL
    | QUESTION_QUESTION_EQUAL
    ;

foreachStatement
    : FOREACH LPAREN (VAR | parameterTypeName (LBRACKET RBRACKET)*) IDENTIFIER IN expression RPAREN controlFlowBody
    ;

whileStatement : WHILE LPAREN expression RPAREN controlFlowBody ;

// do-while（2026-10）：先执行体再判条件（至少执行一次）
doStatement : DO controlFlowBody WHILE LPAREN expression RPAREN SEMI ;

// switch（2026-10）：经典语句形态。节尾语义（半严格，同批次收紧）：非末节必须显式
// break/return/throw/continue 收尾——AstBuilder 解析期校验（C 风格级联写法此前会静默
// 少执行）；末节隐式退出（穿透无处可去，无害）。无 fallthrough；goto case / switch
// 表达式（C# 8）不在范围。
switchStatement : SWITCH LPAREN expression RPAREN LBRACE switchSection* RBRACE ;
switchSection : switchLabel+ statement+ ;
switchLabel : CASE switchTypePattern COLON | CASE expression COLON | DEFAULT COLON ;

// 类型模式标签（2026-10）：case Light l: / case int i when i > 0:
// ——模式备选在前：必有"类型+声明符"并置，与常量/表达式 case（表达式形态）不相交。
// when 是 C# 上下文关键字：文本谓词判定（LT(1)=="when" 且其后不是 ':'——
// `case Light when:` 里 when 是变量名，不是子句）
switchTypePattern : isTypeName IDENTIFIER whenClause? ;
whenClause : { IsWhenTokenAt(1) }? IDENTIFIER expression ;

block : LBRACE statement* RBRACE ;

breakStatement : BREAK SEMI ;
continueStatement : CONTINUE SEMI ;
returnStatement
    : RETURN expression SEMI                        # returnWithValue
    | { IsReturnBoundaryAhead() }? RETURN SEMI      # returnBare
    ;

// Degraded try-catch (2026-08): parsed so AI-written scripts containing
// try-catch execute without a fix-and-retry round trip, but the AstBuilder
// keeps ONLY the try block -- catch/finally clauses are validated for syntax
// and then discarded. Exceptions are NOT caught at runtime: a failing try
// body terminates the script exactly as if no try-catch had been written.
// At least one catch or finally is required (as in C#), so 'try {}' alone
// stays a parse error.
tryStatement : TRY block (catchClause+ finallyClause? | finallyClause) ;

catchClause
    : CATCH LPAREN parameterTypeName (LBRACKET RBRACKET)* IDENTIFIER? RPAREN block
    | CATCH block
    ;

finallyClause : FINALLY block ;

// Degraded throw (degradation partner of tryStatement): parsed and dropped
// by the AstBuilder. Bare 'throw;' and 'throw expr;' are both accepted.
throwStatement : THROW expression? SEMI ;

// Simple '=' is never seen here: it is always consumed inside the expression
// (AssignmentExpression), matching legacy ParseExpressionOrAssignment.
compoundAssignmentStatement : expression compoundAssignOp expression SEMI ;
expressionStatement : expression SEMI ;

// ============================ Expressions ============================
// Layered hierarchy mirroring the legacy parser (weakest binding first).

// Lambda（2026-10，表达式体最小版）：x => expr / (a, b) => expr / () => expr。
// 参数一律无类型标注（动态绑定）；语句体 x => { ... } 刻意不支持（'{' 不起始任何
// 表达式，自然落回报错路径 + LAMBDA_SYNTAX hint 指路）。与括号/cast 表达式的消歧靠
// ALL(*) 自适应预测（cast 先例：unary 层 castExpression 列于 postfix 之前）——判定点
// 都在短前瞻内：IDENTIFIER/'(' 平衡参数表 ')' 之后必须紧跟 ARROW。
// 注意 lambda 体用 expression（非 assignmentExpression）：嵌套 lambda
// （x => y => y + 1）经 expression 备选分支可达；赋值 RHS 槽同理放宽（见下）。
expression
    : lambdaExpression
    | assignmentExpression
    ;

// 语句体（2026-10 T2 批次）：x => { ... } / (a, b) => { ... }——体内 return 经
// ReturnException 取值（CallUserFunction 同骨架）；void 形式无 return 得 null。
// **块备选必须排在表达式备选之前**：'{' 既是 block 起始也是对象字面量起始，ALL(*)
// 歧义时 ANTLR 取最早完整匹配——排前让 '=>' 后的 '{' 一律按块解析，与 C# 消歧一致
//（x => { a = 1 } 缺分号是 C# 同款错误；对象字面量在其余表达式位不受影响）
lambdaExpression
    : IDENTIFIER ARROW block                                      # simpleBlockLambda
    | LPAREN lambdaParamList? RPAREN ARROW block                  # parenBlockLambda
    | IDENTIFIER ARROW expression                                 # simpleLambda
    | LPAREN lambdaParamList? RPAREN ARROW expression             # parenLambda
    ;

// switch 表达式臂：模式 (when 守卫)? => 值；尾逗号宽限（C# 允许）
switchArms : switchArm (COMMA switchArm)* COMMA? ;
switchArm : switchArmPattern whenClause? ARROW expression ;
switchArmPattern
    : isTypeName IDENTIFIER                                       # armTypePattern
    | { IsDiscardPatternAhead() }? IDENTIFIER                     # armDiscard
    | expression                                                  # armConstant
    ;

lambdaParamList : IDENTIFIER (COMMA IDENTIFIER)* ;

// RHS 槽从 assignmentExpression 放宽为 expression：f = x => x + 1 合法（C# 同）。
// 右结合不变（a = b = c 仍经 expression -> assignmentExpression 链条递归）。
assignmentExpression : conditionalExpression (EQUAL expression)? ;

conditionalExpression
    : nullCoalescingExpression (QUESTION expression COLON conditionalExpression)?
    ;

nullCoalescingExpression : orExpression (QUESTION_QUESTION orExpression)* ;

orExpression : andExpression (PIPE_PIPE andExpression)* ;

andExpression : bitwiseOrExpression (AMP_AMP bitwiseOrExpression)* ;

// 位运算层级（2026-09 枚举支持批次）：C# 优先级 || < && < | < ^ < & < 相等性。
// 枚举 flags 组合（BindingFlags.NonPublic | BindingFlags.Instance）与 bool 非短路
// 逻辑都落在这三层；求值语义在 Executor（枚举按底层类型计算后 Enum.ToObject 回填）。
bitwiseOrExpression : bitwiseXorExpression (PIPE bitwiseXorExpression)* ;

bitwiseXorExpression : bitwiseAndExpression (CARET bitwiseAndExpression)* ;

bitwiseAndExpression : isExpression (AMP isExpression)* ;

// 'is' type check + declaration pattern (2026-08 起 'expr is T' 返回 bool；
// 2026-10 批次加 'expr is T x' 声明模式——总是绑定，未命中绑 null，早返回惯用法可用)。
// 悬垂标识符判别结构性干净：表达式语法不存在裸并置标识符
isExpression : asExpression (IS isTypeName IDENTIFIER?)* ;

isTypeName : (builtinType | IDENTIFIER) (DOT IDENTIFIER)* genericParamArgs? (LBRACKET RBRACKET)* ;

asExpression : equalityExpression (AS asTypeName)* ;

// RELAXED (phase 2): generic type arguments allowed in 'as' (legacy quirk 15:
// 'as' bound looser than '<', so 'obj as List<int>' was a parse error).
asTypeName : (builtinType | IDENTIFIER) (DOT IDENTIFIER)* genericParamArgs? (LBRACKET RBRACKET)* ;

equalityExpression
    : comparisonExpression ((EQUAL_EQUAL | BANG_EQUAL) comparisonExpression)*
    ;

comparisonExpression
    : shiftExpression ((LESS | LESS_EQUAL | GREATER | GREATER_EQUAL) shiftExpression)*
    ;

// 移位 << >>（2026-10）：parser 层双 token 序列（LESS LESS / GREATER GREATER）——
// 刻意不加 lexer '<<'/'>>' token：嵌套泛型收尾 List<List<int>> 依赖两个独立 GREATER
// token，词法层合并会炸泛型解析。代价：`a < < b`（带空格）也被当移位（无害宽松）。
// 泛型实参是类型上下文（genericParamArgs），与表达式层互不干扰。
shiftExpression
    : additiveExpression (shiftOp additiveExpression)*
    ;

shiftOp : LESS LESS | GREATER GREATER ;

additiveExpression
    : multiplicativeExpression ((PLUS | MINUS) multiplicativeExpression)*
    ;

multiplicativeExpression
    : unaryExpression ((ASTERISK | SLASH | PERCENT) unaryExpression)*
    ;

unaryExpression
    : (BANG | MINUS | TILDE) unaryExpression   # unaryOpExpr
    | (PLUS_PLUS | MINUS_MINUS) unaryExpression # prefixIncExpr
    | castExpression                            # castExprAlt
    | postfixExpression                         # postfixExprAlt
    ;

// Legacy tries cast first and backtracks; listing castExpression before
// postfixExpression in unaryExpression gives the same preference under ALL(*).
castExpression : LPAREN castTypeName RPAREN unaryExpression ;

// Legacy ParseCastTypeName + ParseGenericTypeArguments (recursive, ", " join).
castTypeName : (builtinType | IDENTIFIER (DOT IDENTIFIER)*) castGenericArgs? ;
castGenericArgs : LESS castTypeName (COMMA castTypeName)* GREATER ;

postfixExpression : primaryExpression postfixOp* ;

// RELAXED (phase 2): legacy allowed only a single dotted type argument in method
// calls / generic type references (quirk 13) and rejected generics in 'as' types
// (quirk 15). The full recursive genericParamArgs (multi-arg + nested) is now used
// for all three, matching what parameter types and casts already supported.
postfixOp
    : QUESTION_DOT IDENTIFIER genericParamArgs? argumentList         # conditionalCallOp
    | QUESTION_DOT IDENTIFIER                                      # conditionalMemberOp
    | DOT IDENTIFIER genericParamArgs? argumentList                # memberCallOp
    | DOT IDENTIFIER                                               # memberAccessOp
    | LBRACKET expression RBRACKET                                 # indexerOp
    | QUESTION LBRACKET expression RBRACKET                       # conditionalIndexerOp
    | genericParamArgs argumentList                                # genericCallOp
    // switch 表达式（C# 8，2026-10 T2 批次）：x switch { 模式 => 值, ... }——臂序首个
    // 命中求值。模式三形态：类型+绑定（int i）、常量/null（表达式）、弃元 _
    //（文本谓词：'_' 后随 '=>'）。when 守卫复用语句形态的 whenClause（上下文关键字）
    | SWITCH LBRACE switchArms RBRACE                              # switchExprOp
    | genericParamArgs { GenericTypeRefFollows() }?                # genericTypeRefOp
    | argumentList                                                 # directCallOp
    | PLUS_PLUS                                                    # postfixIncOp
    | MINUS_MINUS                                                  # postfixDecOp
    ;

argumentList : LPAREN (expression (COMMA expression)*)? RPAREN ;

primaryExpression
    : NUMBER                       # numberLiteral
    | HEX_INTEGER                  # hexLiteral
    | STRING                       # stringLiteral
    | VERBATIM_STRING             # verbatimStringLiteral
    | CHAR                         # charLiteral
    | interpolatedString           # interpolatedStringLiteral
    | BOOLEAN                      # booleanLiteral
    | NULL                         # nullLiteral
    | newExpression                # newExprAlt
    | LPAREN expression RPAREN     # parenExpr
    | builtinType                  # typeKeywordIdentifier
    | defaultExpression            # defaultExprAlt
    | nameofExpression             # nameofExprAlt
    | typeofExpression             # typeofExprAlt
    | IDENTIFIER                   # identifierExpr
    ;

// default(T) — type default value (0/false/null), like C#.
defaultExpression : DEFAULT LPAREN typeNameForDefault RPAREN ;

// nameof(x) — compile-time string of the identifier/member name, like C#.
nameofExpression : NAMEOF LPAREN dottedIdentifier RPAREN ;

// typeof（2026-10 从运行时特判升为语法规则）：实参是类型位语法（点分/泛型/嵌套/数组），
// 不是表达式——此前按"标识符+括号"解析、BuiltinFunctions 按名特判，泛型实参
// （typeof(List<int>)）在表达式路径的 genericTypeRefOp 谓词处永远解析失败。
typeofExpression : TYPEOF LPAREN typeofTypeName RPAREN ;
typeofTypeName : parameterTypeName (LBRACKET RBRACKET)* ;

// Shared dotted type name for default(T) (includes generics).
typeNameForDefault : (builtinType | IDENTIFIER) (DOT IDENTIFIER)* genericParamArgs? ;

// 'new' expressions. Legacy: 'new[] {...}' and 'new T[] {...}' (no size, with
// initializer) both produce ArrayLiteralExpression; 'new T[size]' produces
// NewArrayExpression; 'new T[]' with neither size nor initializer is an error
// (enforced in the AstBuilder, like the legacy parser does).
newExpression
    : NEW LBRACKET RBRACKET LBRACE expressionList? RBRACE                            # implicitlyTypedArray
    | NEW LBRACE objectPropertyList? RBRACE                                          # anonymousObject
    | NEW newTypeName LBRACKET expression? RBRACKET (LBRACKET RBRACKET)* (LBRACE expressionList? RBRACE)? # newArray
    | NEW newTypeName argumentList? newInitializer?                                  # newObject
    ;

// Collection / object initializer on 'new T(...)': C# semantics —
//   new List<int> { 1, 2 }        -> Add(1), Add(2)
//   new Dictionary<K,V> { {k,v} } -> Add(k, v)   (nested brace pair)
//   new Foo { Prop = value }      -> property assignment (object initializer)
// objectProperty is listed BEFORE expression so '{ X = 1 }' prefers the property
// reading over an assignment expression (C# resolves by member lookup at bind time;
// we resolve at build time: any property element => object initializer).
// 尾逗号（NU-181，2026-12）：C# 允许初始化器元素列表以 ',' 结尾（LLM 多行排版的常见
// 收尾）；此前每个 ',' 都强制后随元素，"…,\n};" 报裸 Unexpected token——真正的坑是
// 尾逗号不是跨行（多行无尾逗号自 NU-90 起就解析）。argumentList 刻意不加：C# 的
// 实参列表不允许尾逗号。
newInitializer : LBRACE (initializerElement (COMMA initializerElement)* COMMA?)? RBRACE ;

initializerElement
    : LBRACE expressionList RBRACE   # pairInitializer
    | objectProperty                 # propertyInitializer
    | expression                     # expressionInitializer
    ;

// Legacy: dotted name first (identifiers only), then one generic argument list.
// RELAXED (phase 2): nested generic args allowed (legacy rejected them in 'new').
newTypeName : (builtinType | IDENTIFIER (DOT IDENTIFIER)*) genericParamArgs? ;

// 尾逗号同 NU-181：匿名对象初始化器也是初始化器列表，C# 允许 ',' 结尾
objectPropertyList : objectProperty (COMMA objectProperty)* COMMA? ;
// RELAXED (phase 2): ':' accepted as property separator in addition to '='
// (legacy requires '=', but the docs example used ':').
objectProperty : (IDENTIFIER | STRING) (EQUAL | COLON) expression ;

// 尾逗号（NU-181）：本规则只出现在初始化器上下文（shorthand/隐式数组/newArray/字典
// pair），C# 全部允许 ',' 结尾；argumentList 是独立规则、不受影响
expressionList : expression (COMMA expression)* COMMA? ;

// ============================ String interpolation ============================

interpolatedString : INTERP_START interpPart* INTERP_END ;

interpPart
    : INTERP_TEXT
    | INTERP_ESC_LBRACE
    | LBRACE expression? interpAlignment? interpFormat? RBRACE
    ;

// RELAXED: C# alignment ({x,5} / {x,-5}) — the legacy parser rejects ',' in holes.
interpAlignment : COMMA MINUS? NUMBER ;

// RELAXED: C# format specifier ({x:F2}, {x:0.00}, {x:#,##0}) — the legacy parser
// rejects ':' in holes. Token soup up to the closing brace; the AstBuilder
// re-concatenates token texts into the format string.
interpFormat : COLON (~(RBRACE | LBRACE))+ ;
