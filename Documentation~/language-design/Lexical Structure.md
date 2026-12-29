# 词法结构与语法（Lexical Structure）

> 规范导航：[词法与语法](Lexical%20Structure.md) · [上下文约束](Contextual%20Constraints.md) · [语义](Semantics.md) · [错误处理](Error%20Handling.md) · [返回总索引](../index.md)

## 1. 概述

本语言用于在 Unity 文本中声明局部效果范围与一次性指令。输入文本由以下元素构成：

- **块标签（block）**：为内部正文声明持续生效的效果范围，例如抖动、波浪、逐字显现；
- **单标记（single-markup）**：在文本流当前位置触发一次无内容指令，例如停顿、日志标记；
- **内容（content）**：普通显示文本（可包含已被 TMP 消解的富文本结果）。

本文仅定义词法与上下文无关文法。合法性与契约校验见 [上下文约束](Contextual%20Constraints.md)；运行时语义见 [语义](Semantics.md)；容错恢复见 [错误处理](Error%20Handling.md)。

## 2. 词法规则

### 2.1 标识符（`name`）

标签类型 `type`、方法名 `func`、属性名与具名参数名 `param` 共用 `name` 规则：

1. 首字符必须为 ASCII 小写字母 `a–z`；
2. 后续字符仅允许 ASCII 小写字母 `a–z`、数字 `0–9`、下划线 `_` 或连字符 `-`；
3. 按字符序完全相等比较（`StringComparison.Ordinal`），不进行大小写转换。

示例：`shake`、`play_sound`、`voice-line-2` 合法；`Shake`、`2shake`、`playSound` 非法。

### 2.2 字面量值（`value`）

属性与参数取值仅支持以下三种字面量：

| 类别 | 形式 | 示例 |
| --- | --- | --- |
| 字符串 | 双引号 `"` 界定；仅支持 `\"`（双引号）与 `\\`（反斜杠）两种转义 | `"ui_warning"`、`"Captain \"Nova\""` |
| 数值 | 可选负号 `-`、至少一位整数数字，以及可选的 `.` 加至少一位小数数字 | `42`、`-3`、`0.35`、`1.0` |
| 布尔 | 字面量 `true` 或 `false`（全小写） | `true`、`false` |

数值在词法阶段统一解析为 `number`；是否允许小数或是否超出 `Int32` / `float` 范围，属于契约校验（见 [上下文约束](Contextual%20Constraints.md)）。词法不接受科学计数法（如 `1e3`）、前导小数点（`.5`）或末尾小数点（`1.`）。

### 2.3 空白处理

- 正文 `content` 中的空白原样保留并进入正式文本。
- 标签内部各词法单元（如 `type`、`:`、`=`、`,`、`)` 与 `| scope`）之间允许任意空白（`Character.WhiteSpace`），不构成标识符或值的一部分。

## 3. 语法结构

### 3.1 块标签

显式书写的开始标签有四种组合形式：

```xml
<type>
<type : attr = value>
<type | scope = integer>
<type : attr = value, attr = value | scope = integer>
```

- 属性列表由 `:` 引导，多项以 `,` 分隔，键值之间使用 `=`。
`scope` 与 `mode` 都由 `|` 引导，可用于开始标签和单标记，跟在属性或方法参数之后。每项最多一次，顺序任意。阶段名大小写敏感。
结束标签不携带属性、方法、scope 或 mode。

### 3.2 单标记

单标记表示无内容、无结束标签的一次性指令：

```xml
<type:func>
<type:func(value)>
<type:func(param:value, param:value)>
<type:func(param:value, param:value) | scope = integer>
```

- `func` 必填。
- 参数列表整体可省略；若出现则以 `()` 包围，且只能二选一：
  - **单值形式**：单个 `value`，不写参数名（仅当函数契约恰有一个标注参数时合法，见 C4）；
  - **具名形式**：一个或多个 `param:value`，以 `,` 分隔，键值之间使用 `:`。
- 不得混用单值与具名形式。
- **空圆括号 `<type:func()>` 不合法**：无参数时必须省略括号，写作 `<type:func>`。

### 3.3 内容与保留字符

正文中 `<`、`>`、`&` 为语法保留字符；规范写作转义序列：

| 原字符 | 转义序列 | 示例 |
| --- | --- | --- |
| `<` | `&<` | `温度 &< 0°C` |
| `>` | `&>` | `能量 &> 80%` |
| `&` | `&&` | `R&&D 终端` |

> **当前实现说明（v1.2.0）**：`SyntaxParser.ParseDocument` 在正文中识别到 `&<`、`&>`、`&&` 时会跳过 `index += 2` 以抑制词法诊断，但**尚未执行反转义替换**——`FormalisedText` 与绑定的正文范围中仍保留原双字符序列（`&<`、`&>`、`&&`）。未转义的 `>` 或孤立 `&` 会记录 `Lexical` 诊断并继续保留字符。

除上述保留字符外，其余 Unicode 字符均可直接作为内容。

## 4. 完整示例

```xml
<shake : intensity = 0.5>
    soft <shake : intensity = 14><color=#FF9F43><b>HARD SHAKE</b></color></shake> soft
</shake>
<typer : speed = 16>Hello, <typer : pause(0.4)>welcome to Text Pipeline.</typer>
<audit : mark("checkpoint") | scope = 1>
```

> 开启富文本时，TMP 在输入解析阶段已消费 `<color=#FF9F43>` 与 `<b>` 等原生标记。自定义解析器读取 TMP 产生的字符流，原文切片则在 `FormalisedText` 中保留这些标记。

## 5. EBNF

```ebnf
(* ---------- 基础字符 ---------- *)
any-character        ::= ? any Unicode scalar value ? ;
lowerletter          ::= "a" | "b" | "c" | "d" | "e" | "f" | "g" | "h" | "i" | "j"
                       | "k" | "l" | "m" | "n" | "o" | "p" | "q" | "r" | "s" | "t"
                       | "u" | "v" | "w" | "x" | "y" | "z" ;
digit                ::= "0" | "1" | "2" | "3" | "4" | "5" | "6" | "7" | "8" | "9" ;
space                ::= " " | "\t" | "\n" | "\r" ; (* 实现使用 Character.WhiteSpace *)

(* ---------- 词法单元 ---------- *)
name                 ::= lowerletter { lowerletter | digit | "_" | "-" } ;
type                 ::= name ;
func                 ::= name ;
param                ::= name ;

integer              ::= digit { digit } ;
number               ::= [ "-" ] integer [ "." integer ] ;
string-char          ::= any-character - '"' - "\" | "\" ( '"' | "\" ) ;
quoted-string        ::= '"' { string-char } '"' ;

(* ---------- 公共片段 ---------- *)
value                ::= quoted-string | number | "true" | "false" ;
scope-part           ::= "|" "scope" "=" integer ;
mode-part            ::= "|" "mode" "=" ("Appearance" | "Persistence" | "Disappearance") ;
options              ::= scope-part [ mode-part ] | mode-part [ scope-part ] ;
prop-list            ::= param "=" value { "," param "=" value } ;
single-markup-params ::= value | ( param ":" value { "," param ":" value } ) ;

(* ---------- 块标签 ---------- *)
block-start          ::= "<" type [ ":" prop-list ] [ options ] ">" ;
block-end            ::= "<" "/" type ">" ;
block                ::= block-start { element } block-end ;

(* ---------- 单标记 ---------- *)
single-markup        ::= "<" type ":" func [ "(" single-markup-params ")" ] [ options ] ">" ;

(* ---------- 内容与转义 ---------- *)
escape               ::= "&" ( "<" | ">" | "&" ) ;
text-char            ::= any-character - "<" - ">" - "&" ;
content-item         ::= escape | text-char ;
content              ::= content-item { content-item } ;

(* ---------- 层次 ---------- *)
element              ::= block | single-markup | content ;
root                 ::= { element } ;
```

> `MarkupGrammar.TagTail` 只读一次冒号后的名称。跳过空白后若看到 `=`，按属性解析，例如 `<type:attr=val>`。否则按方法解析，例如 `<type:func>`。属性缺值时进入错误恢复。
