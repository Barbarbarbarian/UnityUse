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
          | "using"
          | "true" | "false" | "null"
```

### 字面量

```
(* 数字：整数或浮点数 *)
Number ::= Digit+ ["." Digit+] [("e" | "E") ["+" | "-"] Digit+] ["f" | "F"]

(* 字符串：普通字符串或插值字符串 *)
StringLiteral ::= '"' {Character | EscapeSequence} '"'

InterpolatedString ::= '$"' {StringPart | Interpolation} '"'
StringPart ::= (* 非花括号的字符串内容 *)
Interpolation ::= '{' Expression '}'

(* 布尔字面量 *)
BooleanLiteral ::= "true" | "false"

(* null 字面量 *)
NullLiteral ::= "null"
```

### 标识符

```
Identifier ::= Letter {Letter | Digit | '_'}*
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
```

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
            | VarDeclaration
            | IfStatement
            | ForStatement
            | ForEachStatement
            | WhileStatement
            | BreakStatement
            | ContinueStatement
            | ReturnStatement
            | Block
            | ExpressionStatement
```

#### Using 语句

```
UsingStatement ::= "using" DottedIdentifier ";"

DottedIdentifier ::= Identifier {"." Identifier}*
```

**说明：**
- `using` 语句用于导入命名空间，允许使用短类型名
- 必须在脚本顶部使用
- 支持点分隔的命名空间（如 `UnityEngine.SceneManagement`）

**示例：**
```csharp
// 导入命名空间
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// 导入后可使用短名称
var scene = SceneManager.GetActiveScene();
var btn = GetComponent<Button>();
```

#### 变量声明

```
VarDeclaration ::= ("var" | BuiltinType | TypeName) Identifier ["=" Expression] StatementEnd

BuiltinType ::= "int" | "float" | "string" | "bool"

TypeName ::= Identifier  (* 支持 Button, GameObject 等自定义类型 *)

StatementEnd ::= ";"
               | (* EOF *)
               | (* 换行后跟 RightBrace *)
               | (* 换行后跟 Statement 开始关键字 *)
```

**说明：**
- `var` 表示类型推断，由初始值确定类型
- 内置类型关键字（`int`、`float`、`string`、`bool`）用于声明对应类型的变量
- 显式类型名（如 `Button`、`GameObject`）用于声明自定义类型变量
- 分号在以下情况可省略：
  - 文件结尾
  - 右花括号 `}` 前
  - 换行后跟语句开始关键字（同一行则不可省略）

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

ForInitializer ::= VarDeclaration | AssignmentExpression
ForIterator ::= AssignmentExpression | ExpressionStatement
```

**示例：**
```csharp
for (var i = 0; i < 10; i++) {
    CreateCube(i);
}

for (i = 0; i < count; i += 2) {
    Process(i);
}
```

#### Foreach 循环

```
ForEachStatement ::= "foreach" "(" "var" Identifier "in" Expression ")" Statement
```

**示例：**
```csharp
foreach (var child in parent.GetChildren()) {
    child.SetActive(true);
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

#### 表达式语句

```
ExpressionStatement ::= Expression StatementEnd
```

---

### 表达式 (Expressions)

#### 运算符优先级（从低到高）

| 优先级 | 运算符 | 结合性 |
|--------|--------|--------|
| 1 (最低) | `?:` (三元条件) | 右结合 |
| 2 | `\|\|` | 左结合 |
| 3 | `&&` | 左结合 |
| 4 | `as` | 左结合 |
| 5 | `==` `!=` | 左结合 |
| 6 | `<` `<=` `>` `>=` | 左结合 |
| 7 | `+` `-` | 左结合 |
| 8 | `*` `/` `%` | 左结合 |
| 9 | `!` `-` (前缀一元) `++` `--` (前缀) | 右结合 |
| 10 (最高) | `.` `[]` `()` `++` `--` (后缀) | 左结合 |

#### 表达式语法

```
Expression ::= ConditionalExpression
             | AssignmentExpression

(* 三元条件表达式 *)
ConditionalExpression ::= OrExpression
                         [("?" Expression ":" ConditionalExpression)]

(* 逻辑或 *)
OrExpression ::= AndExpression {"||" AndExpression}*

(* 逻辑与 *)
AndExpression ::= AsExpression {"&&" AsExpression}*

(* as 类型转换 *)
AsExpression ::= EqualityExpression {"as" Identifier}*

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
                  | IndexerAccess
                  | MethodCall
                  | PostfixIncrement
                  | PostfixDecrement

MemberAccess ::= "." Identifier [GenericArguments] [MethodCall]
               | "." Identifier  (* 属性访问 *)

IndexerAccess ::= "[" Expression "]"

MethodCall ::= "(" [ArgumentList] ")"

PostfixIncrement ::= "++"
PostfixDecrement ::= "--"

GenericArguments ::= "<" DottedTypeName ">"

DottedTypeName ::= Identifier {"." Identifier}*
```

#### 赋值表达式

```
AssignmentExpression ::= PostfixExpression AssignmentOperator Expression

AssignmentOperator ::= "=" | "+=" | "-=" | "*=" | "/=" | "%="
```

**说明：** 复合赋值 `a += b` 等价于 `a = a + b`

#### 基本表达式 (Primary Expressions)

```
PrimaryExpression ::= Number
                     | StringLiteral
                     | InterpolatedString
                     | BooleanLiteral
                     | NullLiteral
                     | NewExpression
                     | ArrayLiteral
                     | ObjectLiteral
                     | ParenthesizedExpression
                     | TypeKeywordAsIdentifier
                     | Identifier
                     | GenericMethodCall

(* new 表达式 *)
NewExpression ::= "new" TypeName [Arguments | ArrayInitializer]

TypeName ::= Identifier | TypeKeyword | QualifiedTypeName
TypeKeyword ::= "int" | "float" | "string" | "bool"
QualifiedTypeName ::= DottedIdentifier  (* 如 UnityEngine.Vector3 *)

Arguments ::= "(" [ArgumentList] ")"

ArgumentList ::= Expression {"," Expression}*

ArrayInitializer ::= "[" "]" "{" [ExpressionList] "}"

(* 数组字面量 *)
ArrayLiteral ::= "[" [ExpressionList] "]"

ExpressionList ::= Expression {"," Expression}*

(* 对象字面量 *)
ObjectLiteral ::= "{" [PropertyList] "}"

PropertyList ::= Property {"," Property} [","]  (* 允许尾随逗号 *)

Property ::= PropertyName ":" Expression

PropertyName ::= Identifier | StringLiteral

(* 括号表达式 *)
ParenthesizedExpression ::= "(" Expression ")"

(* 类型关键字作为标识符（用于静态方法调用） *)
TypeKeywordAsIdentifier ::= ("int" | "float" | "string" | "bool")  (* 后跟 "." *)

(* 泛型方法调用 *)
GenericMethodCall ::= Identifier GenericArguments "(" [ArgumentList] ")"
```

**示例：**

```csharp
// 字面量
42
3.14f
"Hello"
$"Value: {x}"
true
null

// new 表达式
new Vector3(1, 2, 3)
new GameObject("Enemy")
new int[] { 1, 2, 3 }

// 数组字面量
[1, 2, 3]
[new Vector3(0, 0, 0), new Vector3(1, 1, 1)]
["red", "green", "blue"]

// 对象字面量
{ name: "Player", health: 100 }
{ "x": 10, "y": 20 }

// 括号表达式
(a + b) * c

// 类型关键字静态方法
int.Parse("42")
string.Format("{0}", value)

// 泛型方法调用
GetComponent<Rigidbody>()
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
            | ExpressionStatement

UsingStatement ::= "using" DottedIdentifier ";"
DottedIdentifier ::= Identifier {"." Identifier}*

VarDeclaration ::= ("var" | BuiltinType | TypeName) Identifier ["=" Expression] StatementEnd
BuiltinType ::= "int" | "float" | "string" | "bool"
TypeName ::= Identifier
StatementEnd ::= [";"]

IfStatement ::= "if" "(" Expression ")" Statement ["else" Statement]

ForStatement ::= "for" "(" [ForInitializer] ";" [Expression] ";" [ForIterator] ")" Statement
ForInitializer ::= VarDeclaration | ExpressionStatement
ForIterator ::= ExpressionStatement

ForEachStatement ::= "foreach" "(" "var" Identifier "in" Expression ")" Statement

WhileStatement ::= "while" "(" Expression ")" Statement

BreakStatement ::= "break" [";"]
ContinueStatement ::= "continue" [";"]
ReturnStatement ::= "return" [Expression] [";"]

Block ::= "{" Statement* "}"

ExpressionStatement ::= Expression StatementEnd

(* === 表达式 === *)
Expression ::= ConditionalExpression
             | AssignmentExpression

ConditionalExpression ::= OrExpression ["?" Expression ":" ConditionalExpression]

OrExpression ::= AndExpression {"||" AndExpression}*

AndExpression ::= AsExpression {"&&" AsExpression}*

AsExpression ::= EqualityExpression {"as" Identifier}*

EqualityExpression ::= ComparisonExpression {("==" | "!=") ComparisonExpression}*

ComparisonExpression ::= AdditiveExpression {("<" | "<=" | ">" | ">=") AdditiveExpression}*

AdditiveExpression ::= MultiplicativeExpression {("+" | "-") MultiplicativeExpression}*

MultiplicativeExpression ::= UnaryExpression {("*" | "/" | "%") UnaryExpression}*

UnaryExpression ::= ("!" | "-") UnaryExpression
                  | ("++" | "--") UnaryExpression
                  | PostfixExpression

PostfixExpression ::= PrimaryExpression {PostfixOperator}*

PostfixOperator ::= "." Identifier [GenericArguments] [Arguments]
                  | "[" Expression "]"
                  | Arguments
                  | "++"
                  | "--"

GenericArguments ::= "<" DottedTypeName ">"
DottedTypeName ::= Identifier {"." Identifier}*

AssignmentExpression ::= PostfixExpression ("=" | "+=" | "-=" | "*=" | "/=" | "%=") Expression

PrimaryExpression ::= Literal
                    | NewExpression
                    | ArrayLiteral
                    | ObjectLiteral
                    | ParenthesizedExpression
                    | GenericMethodCall
                    | TypeKeywordAccess
                    | Identifier

Literal ::= Number | StringLiteral | InterpolatedString | BooleanLiteral | NullLiteral

NewExpression ::= "new" TypeName [Arguments | ("[" "]" "{" ExpressionList "}")]
TypeName ::= Identifier | TypeKeyword | QualifiedTypeName
TypeKeyword ::= "int" | "float" | "string" | "bool"
QualifiedTypeName ::= DottedIdentifier  (* 如 UnityEngine.SceneManagement.SceneManager *)

ArrayLiteral ::= "[" [ExpressionList] "]"
ObjectLiteral ::= "{" [PropertyList] "}"
PropertyList ::= Property {"," Property}
Property ::= (Identifier | StringLiteral) ":" Expression

ParenthesizedExpression ::= "(" Expression ")"

GenericMethodCall ::= Identifier GenericArguments Arguments

TypeKeywordAccess ::= ("int" | "float" | "string" | "bool") "." Identifier

Arguments ::= "(" [ExpressionList] ")"
ExpressionList ::= Expression {"," Expression}*
```

---

## 与 C# 的差异

| 特性 | UCMD | C# |
|------|------|-----|
| 变量声明 | `var`、基本类型关键字或显式类型名 | 支持所有显式类型和泛型 |
| 对象字面量 | `{ key: value }` | 无（使用匿名类型） |
| 数组初始化 | `[a, b]` 或 `new T[] { }` | `new T[] { }` 或 `new[] { }` |
| Lambda | 不支持 | 支持 |
| 类定义 | 不支持 | 支持 |
| 异常处理 | 不支持 | 支持 |
| 方法定义 | 不支持 | 支持 |
| 泛型 | 仅方法调用和对象创建（如 `GetComponent<T>()`、`new List<string>()`） | 类、方法、接口、变量类型声明 |
| 扩展方法 | 支持（需先 using 或完全限定名） | 支持 |
| 枚举参数 | 支持 int/string 自动转换 | 需要显式类型 |

---

## 参考文件

- 词法分析器：`UnityUsePackage/Runtime/ScriptExecutor/Lexer.cs`
- 语法分析器：`UnityUsePackage/Runtime/ScriptExecutor/Parser.cs`
- Token 类型：`UnityUsePackage/Runtime/ScriptExecutor/TokenType.cs`
- 语言教程：`Docs/ScriptLanguage.md`