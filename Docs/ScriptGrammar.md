# UCMD 脚本语言语法规范 (EBNF)

本文档使用 EBNF (Extended Backus-Naur Form) 形式化描述 UCMD 脚本语言的语法。

## EBNF 符号约定

| 符号 | 含义 | 示例 |
|------|------|------|
| `=` | 定义 | `规则 = 定义` |
| `,` | 连接 | `A, B` 表示 A 后跟 B |
| `\|` | 选择 | `A \| B` 表示 A 或 B |
| `[ ]` | 可选（0 或 1 次） | `[optional]` |
| `{ }` | 重复（0 或多次） | `{item}*` |
| `( )` | 分组 | `(A \| B), C` |
| `" "` | 终结符（字面量） | `"if"`, `"var"` |
| `' '` | 终端符（单字符） | `'('`, `')'` |
| `(* *)` | 注释 | `(* 这是注释 *)` |
| `?` | 可选（后缀） | `item?` 等价于 `[item]` |
| `*` | 重复0次或多次（后缀） | `item*` 等价于 `{item}` |
| `+` | 重复1次或多次（后缀） | `item+` 等价于 `item, {item}` |

---

## 词法元素 (Lexical Elements)

### 关键字

```
Keyword ::= "var" | "int" | "float" | "string" | "bool"
          | "if" | "else"
          | "for" | "foreach" | "while" | "in"
          | "new" | "as"
          | "break" | "continue" | "return"
          | "void" | "function"
          | "using"
          | "true" | "false" | "null"
```

### 注释

```
Comment ::= "//" {Character}*  (* 单行注释，直到行尾 *)
          | "/*" {Character} "*/"  (* 多行注释 *)
```

### 字面量

```
(* 数字：整数或浮点数 *)
Number ::= Digit+ ["." Digit+] [("e" | "E") ["+" | "-"] Digit+] [("f" | "F")]

(* 字符串：不支持换行 *)
StringLiteral ::= '"' {Character | EscapeSequence} '"'

EscapeSequence ::= '\' ('n' | 't' | 'r' | '\' | '"')

(* 插值字符串：允许换行 *)
InterpolatedString ::= '$"' {StringPart | Interpolation} '"'
StringPart ::= (* 非花括号的字符串内容，支持 {{ 和 }} 转义为字面量 { 和 } *)
Interpolation ::= '{' Expression '}'

(* 布尔字面量 *)
BooleanLiteral ::= "true" | "false"

(* null 字面量 *)
NullLiteral ::= "null"
```

### 标识符

```
Identifier ::= (Letter | '_') {Letter | Digit | '_'}*
```

### 运算符

```
(* 算术运算符 *)
Plus ::= "+"
Minus ::= "-"
Asterisk ::= "*"
Slash ::= "/"
Percent ::= "%"

(* 自增/自减 *)
Increment ::= "++"
Decrement ::= "--"

(* 复合赋值 *)
PlusEqual ::= "+="
MinusEqual ::= "-="
StarEqual ::= "*="
SlashEqual ::= "/="
PercentEqual ::= "%="

(* 赋值与比较 *)
Equal ::= "="
EqualEqual ::= "=="
BangEqual ::= "!="
Less ::= "<"
LessEqual ::= "<="
Greater ::= ">"
GreaterEqual ::= ">="

(* 逻辑运算符 *)
Bang ::= "!"
And ::= "&&"
Or ::= "||"

(* 空条件与空合并运算符 *)
QuestionDot ::= "?."
QuestionQuestion ::= "??"
QuestionQuestionEqual ::= "??="
```

**说明：** 单独的 `&` 和 `|` 不是有效运算符。

### 分隔符

```
LeftParen ::= "("
RightParen ::= ")"
LeftBrace ::= "{"
RightBrace ::= "}"
LeftBracket ::= "["
RightBracket ::= "]"
Comma ::= ","
Dot ::= "."
Semicolon ::= ";"
Colon ::= ":"
Question ::= "?"
```

---

## 语法规则 (Grammar Rules)

### 程序结构

```
Program ::= Statement*
```

### 语句 (Statements)

```
Statement ::= UsingStatement
            | FunctionDeclaration
            | VarDeclaration
            | IfStatement
            | ForStatement
            | ForEachStatement
            | WhileStatement
            | BreakStatement
            | ContinueStatement
            | ReturnStatement
            | Block
            | AssignmentStatement
            | ExpressionStatement
```

#### Using 语句

```
UsingStatement ::= "using" DottedIdentifier [";"]
```

**说明：**
- `using` 语句用于导入命名空间，允许使用短类型名
- 支持点分隔的命名空间（如 `UnityEngine.SceneManagement`）
- 分号可选

**示例：**
```csharp
using UnityEngine.SceneManagement;
using UnityEngine.UI
```

#### 函数声明

```
FunctionDeclaration ::= ReturnType Identifier "(" [ParameterList] ")" Block

ReturnType ::= "void" | "function" | TypeName

ParameterList ::= Parameter {"," Parameter}*

Parameter ::= TypeName Identifier   (* typed 风格 *)
            | Identifier             (* untyped 风格 *)

TypeName ::= Identifier {"." Identifier}*
           | BuiltinType
           | BuiltinType {"." Identifier}*

BuiltinType ::= "int" | "float" | "string" | "bool"
```

**说明：**
- `void` 和 `function` 均可作为返回类型关键字，语义相同（无返回值）
- 返回类型声明为装饰性，运行时忽略
- 参数支持两种风格：typed（`int x, string name`）和 untyped（`x, name`），同一函数内不可混用
- typed 风格的类型标注支持泛型（`List<string> items`）和点分隔类型（`UnityEngine.Vector3 pos`）
- 函数声明支持前向引用（预扫描注册，可在定义前调用）

**示例：**
```csharp
// void 返回类型
void Start() {
    Debug.Log("Hello");
}

// function 返回类型（与 void 等价）
function Update() {
    counter++;
}

// typed 风格参数
float CalculateDamage(float baseDamage, float multiplier) {
    return baseDamage * multiplier;
}

// untyped 风格参数
function SpawnEnemy(name, count) {
    for (var i = 0; i < count; i++) {
        new GameObject(name + "_" + i);
    }
}
```

#### 变量声明

```
VarDeclaration ::= ("var" | BuiltinType | TypeName) Identifier ["=" Expression] ";"

BuiltinType ::= "int" | "float" | "string" | "bool"

TypeName ::= Identifier  (* 支持 Button, GameObject 等自定义类型 *)
```

**说明：**
- `var` 表示类型推断，由初始值确定类型
- 内置类型关键字（`int`、`float`、`string`、`bool`）用于声明对应类型的变量
- 显式类型名（如 `Button`、`GameObject`）用于声明自定义类型变量
- 分号必需
- 允许跨行的初始化表达式：对象初始化 `new { ... }`、数组初始化 `new Type[] { ... }`、`new[] { ... }`

**示例：**
```csharp
// 类型推断
var name = "Player";
var count = 10;

// 内置类型
int health = 100;
float speed = 5.5f;
string message = "Hello";
bool isVisible = true;

// 显式类型
Button saveBtn = null;
GameObject enemy = new GameObject("Enemy");
Transform playerTransform = player.transform;
```

#### 条件语句

```
IfStatement ::= "if" "(" Expression ")" Statement ["else" Statement]
```

**示例：**
```csharp
if (health <= 0) {
    Die();
}

if (x > 0) {
    positive = true;
} else {
    positive = false;
}
```

#### For 循环

```
ForStatement ::= "for" "("
                      [ForInitializer] ";"
                      [Expression] ";"
                      [ForIterator] ")"
                  Statement

ForInitializer ::= ("var" | "int" | "float") Identifier ["=" Expression] ";"
                 | AssignmentOrExpression

ForIterator ::= AssignmentOrExpression

AssignmentOrExpression ::= PostfixExpression [("=" | "+=" | "-=" | "*=" | "/=" | "%=") Expression]
```

**说明：** `for` 的初始化部分支持 `var`、`int`、`float` 作为变量声明类型，也支持赋值表达式和普通表达式作为初始化和迭代。

**示例：**
```csharp
for (var i = 0; i < 10; i++) {
    CreateCube(i);
}

for (int i = 0; i < count; i += 2) {
    Process(i);
}

for (i = 0; i < count; i++) {
    DoSomething(i);
}
```

#### Foreach 循环

```
ForEachStatement ::= "foreach" "(" ("var" | TypeName) Identifier "in" Expression ")" Statement
```

**说明：** `foreach` 支持 `var` 或显式类型标注声明迭代变量。类型标注为装饰性，运行时忽略。

**示例：**
```csharp
// var 风格
foreach (var child in parent.GetChildren()) {
    child.SetActive(true);
}

// 显式类型风格
foreach (Transform child in transform) {
    child.position = Vector3.zero;
}
```

#### While 循环

```
WhileStatement ::= "while" "(" Expression ")" Statement
```

**示例：**
```csharp
while (enemyCount > 0) {
    SpawnEnemy();
    enemyCount--;
}
```

#### 跳转语句

```
BreakStatement ::= "break" [";"]
ContinueStatement ::= "continue" [";"]
ReturnStatement ::= "return" [Expression] [";"]
```

**示例：**
```csharp
while (true) {
    if (found) break;
    if (skip) continue;
    if (done) return result;
}
```

#### 代码块

```
Block ::= "{" Statement* "}"
```

#### 赋值与表达式语句

```
AssignmentStatement ::= PostfixExpression AssignmentOperator Expression ";"

AssignmentOperator ::= "=" | "+=" | "-=" | "*=" | "/=" | "%="

ExpressionStatement ::= Expression ";"
```

**说明：**
- 赋值语句的复合赋值 `a += b` 等价于 `a = a + b`
- 分号必需

---

### 表达式 (Expressions)

#### 运算符优先级（从低到高）

| 优先级 | 运算符 | 结合性 |
|--------|--------|--------|
| 1 (最低) | `=` (赋值) | 右结合 |
| 2 | `?:` (三元条件) | 右结合 |
| **3** | **`??` (null 合并)** | **左结合** |
| 4 | `\|\|` | 左结合 |
| 5 | `&&` | 左结合 |
| 6 | `as` | 左结合 |
| 7 | `==` `!=` | 左结合 |
| 8 | `<` `<=` `>` `>=` | 左结合 |
| 9 | `+` `-` | 左结合 |
| 10 | `*` `/` `%` | 左结合 |
| 11 | `!` `-` (前缀一元) `++` `--` (前缀) `(Type)` (类型转换) | 右结合 |
| 12 (最高) | `.` `?.` `[]` `()` `++` `--` (后缀) | 左结合 |

#### 表达式语法

```
Expression ::= AssignmentExpression

(* 赋值表达式（右结合）：仅在表达式上下文中支持简单赋值 *)
AssignmentExpression ::= ConditionalExpression ["=" AssignmentExpression]

(* 三元条件表达式（右结合） *)
ConditionalExpression ::= NullCoalescingExpression [("?" Expression ":" ConditionalExpression)]

(* null 合并（左结合） *)
NullCoalescingExpression ::= OrExpression {"??" OrExpression}*

(* 逻辑或 *)
OrExpression ::= AndExpression {"||" AndExpression}*

(* 逻辑与 *)
AndExpression ::= AsExpression {"&&" AsExpression}*

(* as 类型转换 *)
AsExpression ::= EqualityExpression {"as" TypeName}*

(* 相等比较 *)
EqualityExpression ::= ComparisonExpression {("==" | "!=") ComparisonExpression}*

(* 大小比较 *)
ComparisonExpression ::= AdditiveExpression {("<" | "<=" | ">" | ">=") AdditiveExpression}*

(* 加减法 *)
AdditiveExpression ::= MultiplicativeExpression {("+" | "-") MultiplicativeExpression}*

(* 乘除模 *)
MultiplicativeExpression ::= UnaryExpression {("*" | "/" | "%") UnaryExpression}*

(* 一元表达式 *)
UnaryExpression ::= ("!" | "-") UnaryExpression
                  | ("++" | "--") UnaryExpression
                  | PostfixExpression

(* 后缀表达式 *)
PostfixExpression ::= PrimaryExpression {PostfixOperator}*

PostfixOperator ::= MemberAccess
                  | NullConditionalMemberAccess
                  | IndexerAccess
                  | DirectMethodCall
                  | GenericMethodCall
                  | GenericTypeReferenceAccess    (* 泛型类型引用后跟 . 或 [，如 Type<T>.Member *)
                  | PostfixIncrement
                  | PostfixDecrement

(* 成员访问（属性或方法） *)
MemberAccess ::= "." Identifier [GenericArguments] [Arguments]
               | "." Identifier  (* 属性访问 *)

(* null 条件成员访问 *)
NullConditionalMemberAccess ::= "?." Identifier [GenericArguments] [Arguments]

(* 索引器访问 *)
IndexerAccess ::= "[" Expression "]"

(* 直接方法调用（无目标，如全局函数调用） *)
DirectMethodCall ::= "(" [ArgumentList] ")"

(* 泛型方法调用（标识符后直接跟 <T>，如 GetComponent<Rigidbody>()） *)
GenericMethodCall ::= GenericArguments "(" [ArgumentList] ")"

(* 泛型类型引用访问：Identifier<T> 后跟 . 静态成员或 [ 索引器 *)
(* 如 List<int>.Count、Dictionary<string,int>.Comparer *)
GenericTypeReferenceAccess ::= GenericArguments ("." | "?." | "[")

(* 后缀自增/自减 *)
PostfixIncrement ::= "++"
PostfixDecrement ::= "--"

(* 泛型类型参数 *)
GenericArguments ::= "<" DottedTypeName {"," DottedTypeName}* ">"
DottedTypeName ::= (Identifier | TypeKeyword) {"." Identifier}*
TypeKeyword ::= "int" | "float" | "string" | "bool"
```

**泛型说明：**
- 泛型类型参数（`<T>`）可用于方法调用（`GetComponent<Rigidbody>()`）、对象创建（`new List<string>()`）和泛型类型静态成员访问（`Type<T>.StaticMember`）
- 泛型实参的类型解析**与普通类型一致**：支持完全限定名、核心短名（如 `List`、`GameObject`），以及通过 `using` 导入的命名空间短名（如 `using MyNamespace;` 后可用 `Method<MyType>()`）
- `Type<T>.Member` 形式中，`Type<T>` 被解析为泛型类型引用，后续可跟 `.` 成员访问或 `[` 索引器
- 用 lookahead 区分泛型方法调用（`<T>(`）与泛型类型引用（`<T>.` / `<T>[`）

#### 基本表达式 (Primary Expressions)

```
PrimaryExpression ::= Literal
                     | NewExpression
                     | CastExpression
                     | ParenthesizedExpression
                     | TypeKeywordAccess
                     | Identifier

Literal ::= Number | StringLiteral | InterpolatedString | BooleanLiteral | NullLiteral

(* 括号表达式 *)
ParenthesizedExpression ::= "(" Expression ")"

(* 类型关键字作为标识符（用于静态方法调用，后跟 "."） *)
TypeKeywordAccess ::= ("int" | "float" | "string" | "bool")
```

#### 类型转换

```
(* C 风格强制类型转换（转换失败时抛出异常） *)
CastExpression ::= "(" TypeName ")" UnaryExpression

(* as 安全类型转换（转换失败时返回 null） *)
AsExpression ::= ... "as" TypeName  (* 参见上方表达式语法 *)
```

**说明：**
- `(Type)expr`：强制类型转换，失败时抛出异常
- `expr as Type`：安全类型转换，失败时返回 `null`
- 类型名支持内置类型关键字、标识符、完全限定名和泛型类型（如 `(List<int>)obj`）

**示例：**
```csharp
// C 风格强制转换
int f = (int)3.14f;
var obj = (GameObject)collider;

// as 安全转换
var rb = collider as Rigidbody;
var cam = obj as UnityEngine.Camera;
```

#### new 表达式

```
NewExpression ::= "new" NewTarget [Arguments | ArrayInitializer]

NewTarget ::= ImplicitlyTypedArray
            | AnonymousObject
            | TypeName [GenericArguments]

(* 隐式类型数组 *)
ImplicitlyTypedArray ::= "[" "]" "{" [ExpressionList] "}"

(* 匿名对象 *)
AnonymousObject ::= "{" [PropertyList] "}"
PropertyList ::= Property {"," Property}
Property ::= PropertyName "=" Expression
PropertyName ::= Identifier | StringLiteral

(* 类型名 *)
TypeName ::= Identifier {"." Identifier}*
           | TypeKeyword

(* 泛型类型参数（用于构造函数，如 new List<string>()） *)
GenericArguments ::= "<" DottedTypeName {"," DottedTypeName}* ">"

(* 构造函数参数 *)
Arguments ::= "(" [ArgumentList] ")"

(* 数组初始化器 *)
ArrayInitializer ::= "[" [SizeExpression] "]" ["{" [ExpressionList] "}"]
SizeExpression ::= Expression

ArgumentList ::= Expression {"," Expression}*
ExpressionList ::= Expression {"," Expression}*
```

**说明：**
- `new Type(args)`：构造对象
- `new Type<T>(args)`：构造泛型对象
- `new[] { elem1, elem2 }`：隐式类型数组
- `new Type[] { elem1, elem2 }`：显式类型数组（隐式大小）
- `new Type[size]`：指定大小的数组
- `new Type[size] { elem1, elem2 }`：指定大小并带初始化器
- `new { key = value }`：匿名对象（使用 `=` 语法）

**示例：**
```csharp
// 构造对象
new Vector3(1, 2, 3)
new GameObject("Enemy")

// 泛型类型构造
new List<string>()
new Dictionary<string, int>()

// 数组创建
new[] { 1, 2, 3 }
new int[] { 1, 2, 3 }
new GameObject[5]
new Vector3[3] { new Vector3(0,0,0), new Vector3(1,1,1), new Vector3(2,2,2) }

// 匿名对象
new { name = "Player", health = 100 }
new { "x": 10, "y": 20 }
```

---

## 完整语法汇总

```
(* === 程序 === *)
Program ::= Statement*

(* === 语句 === *)
Statement ::= UsingStatement
            | VarDeclaration
            | IfStatement
            | ForStatement
            | ForEachStatement
            | WhileStatement
            | BreakStatement
            | ContinueStatement
            | ReturnStatement
            | Block
            | AssignmentStatement
            | ExpressionStatement

UsingStatement ::= "using" DottedIdentifier [";"]
DottedIdentifier ::= Identifier {"." Identifier}*

FunctionDeclaration ::= ReturnType Identifier "(" [ParameterList] ")" Block
ReturnType ::= "void" | "function" | TypeName
ParameterList ::= Parameter {"," Parameter}*
Parameter ::= TypeName Identifier | Identifier

VarDeclaration ::= ("var" | BuiltinType | TypeName) Identifier ["=" Expression] ";"
BuiltinType ::= "int" | "float" | "string" | "bool"
TypeName ::= Identifier {"." Identifier}*

IfStatement ::= "if" "(" Expression ")" Statement ["else" Statement]

ForStatement ::= "for" "(" [ForInitializer] ";" [Expression] ";" [ForIterator] ")" Statement
ForInitializer ::= ("var" | "int" | "float") Identifier ["=" Expression] ";"
                 | AssignmentOrExpression
ForIterator ::= AssignmentOrExpression
AssignmentOrExpression ::= PostfixExpression [("=" | "+=" | "-=" | "*=" | "/=" | "%=") Expression]

ForEachStatement ::= "foreach" "(" ("var" | TypeName) Identifier "in" Expression ")" Statement

WhileStatement ::= "while" "(" Expression ")" Statement

BreakStatement ::= "break" [";"]
ContinueStatement ::= "continue" [";"]
ReturnStatement ::= "return" [Expression] [";"]

Block ::= "{" Statement* "}"

AssignmentStatement ::= PostfixExpression ("=" | "+=" | "-=" | "*=" | "/=" | "%=" | "??=") Expression ";"
ExpressionStatement ::= Expression ";"

(* === 表达式 === *)
Expression ::= AssignmentExpression

AssignmentExpression ::= ConditionalExpression ["=" AssignmentExpression]

ConditionalExpression ::= NullCoalescingExpression ["?" Expression ":" ConditionalExpression]

(* null 合并（左结合） *)
NullCoalescingExpression ::= OrExpression {"??" OrExpression}*

OrExpression ::= AndExpression {"||" AndExpression}*

AndExpression ::= AsExpression {"&&" AsExpression}*

AsExpression ::= EqualityExpression {"as" TypeName}*

EqualityExpression ::= ComparisonExpression {("==" | "!=") ComparisonExpression}*

ComparisonExpression ::= AdditiveExpression {("<" | "<=" | ">" | ">=") AdditiveExpression}*

AdditiveExpression ::= MultiplicativeExpression {("+" | "-") MultiplicativeExpression}*

MultiplicativeExpression ::= UnaryExpression {("*" | "/" | "%") UnaryExpression}*

UnaryExpression ::= ("!" | "-") UnaryExpression
                  | ("++" | "--") UnaryExpression
                  | PostfixExpression

PostfixExpression ::= PrimaryExpression {PostfixOperator}*

PostfixOperator ::= "." Identifier [GenericArguments] [Arguments]
                  | "?." Identifier [GenericArguments] [Arguments]  (* null 条件访问 *)
                  | "[" Expression "]"
                  | Arguments
                  | GenericArguments Arguments  (* 泛型方法调用 *)
                  | GenericArguments ("." | "?." | "[")  (* 泛型类型引用访问，如 Type<T>.Member *)
                  | "++"
                  | "--"

GenericArguments ::= "<" DottedTypeName {"," DottedTypeName}* ">"
DottedTypeName ::= (Identifier | TypeKeyword) {"." Identifier}*
TypeKeyword ::= "int" | "float" | "string" | "bool"
TypeName ::= Identifier {"." Identifier}* | TypeKeyword

Arguments ::= "(" [ExpressionList] ")"
ExpressionList ::= Expression {"," Expression}*

(* === 基本表达式 === *)
PrimaryExpression ::= Literal
                    | NewExpression
                    | CastExpression
                    | ParenthesizedExpression
                    | TypeKeywordAccess
                    | Identifier

Literal ::= Number | StringLiteral | InterpolatedString | BooleanLiteral | NullLiteral

NewExpression ::= "new" NewTarget [Arguments | ArrayInitializer]
NewTarget ::= "[" "]" "{" [ExpressionList] "}"                    (* 隐式类型数组 *)
            | "{" [PropertyList] "}"                               (* 匿名对象 *)
            | TypeName [GenericArguments]                          (* 类型构造 *)
PropertyList ::= Property {"," Property}
Property ::= (Identifier | StringLiteral) "=" Expression

CastExpression ::= "(" TypeName ")" UnaryExpression

ParenthesizedExpression ::= "(" Expression ")"

TypeKeywordAccess ::= ("int" | "float" | "string" | "bool")  (* 后跟 "." 用于静态成员访问 *)

ArrayInitializer ::= "[" [Expression] "]" ["{" [ExpressionList] "}"]
```

---

## 与 C# 的差异

| 特性 | UCMD | C# |
|------|------|-----|
| 变量声明 | `var`、基本类型关键字或显式类型名 | 支持所有显式类型和泛型 |
| 匿名对象 | `new { key = value }` | `new { key = value }` |
| 数组初始化 | `new T[] { }`、`new[] { }`、`new T[n]` | `new T[] { }`、`new[] { }`、`new T[n]` |
| 对象字面量 | 不支持 | 不支持（使用匿名对象） |
| Lambda | 不支持 | 支持 |
| 类定义 | 不支持 | 支持 |
| 异常处理 | 不支持 | 支持 |
| 函数定义 | 顶层函数（`void`/`function`/类型名），不支持类方法 | 支持类方法、Lambda、匿名函数和委托 |
| 泛型 | 方法调用、对象创建、类型转换和函数参数 | 类、方法、接口、变量类型声明 |
| 复合赋值 | 仅在语句上下文中支持（`a += b;`） | 表达式和语句均支持 |
| 扩展方法 | 支持（需先 using 或完全限定名） | 支持 |
| 枚举参数 | 支持 int/string 自动转换 | 需要显式类型 |
| null 安全运算符 | `?.` `??` `??=` | `?.` `??` `??=` `?[` |

---

## 参考文件

- Token 类型：`UnityUsePackage/Runtime/ScriptExecutor/TokenType.cs`
- 词法分析器：`UnityUsePackage/Runtime/ScriptExecutor/Lexer.cs`
- 语法分析器：`UnityUsePackage/Runtime/ScriptExecutor/Parser.cs`
- 语句解析：`UnityUsePackage/Runtime/ScriptExecutor/Parser/StatementParser.cs`
- 表达式解析：`UnityUsePackage/Runtime/ScriptExecutor/Parser/ExpressionParser.cs`
- AST 节点：`UnityUsePackage/Runtime/ScriptExecutor/Ast/`
- 语言教程：`Docs/ScriptLanguage.md`
