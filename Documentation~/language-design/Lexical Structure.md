# 词法结构与语法（Lexical Structure）

> 规范导航：[词法与语法](Lexical%20Structure.md) · [上下文约束](Contextual%20Constraints.md) · [语义](Semantics.md) · [错误处理](Error%20Handling.md) · [返回总索引](../index.md)

## 1. 概述

本语言用于在 Unity 文本中声明局部效果范围与一次性指令。输入字符流由三种元素构成：

- **块标签（block）**：包住内部正文，声明持续生效的效果范围（如波浪、抖动、逐字显现）。
- **单标记（single-markup）**：在文本当前位置插入的一次性指令，无正文、无结束标签（如停顿、审计标记）。
- **内容（content）**：普通显示文本（可包含已被 TMP 消解的富文本结果）。

本文仅定义词法与上下文无关文法。合法性与契约校验见 [上下文约束](Contextual%20Constraints.md)；运行时语义见 [语义](Semantics.md)；容错恢复见 [错误处理](Error%20Handling.md)。

## 2. 词法规则

### 2.1 标识符（`name`）

标签名 `type`、方法名 `func`、属性名与具名参数名 `param` 共用 `name` 规则：

1. 首字符必须为 ASCII 小写字母 `a–z`；
2. 后续字符仅允许 ASCII 小写字母 `a–z`、数字 `0–9`、下划线 `_` 或连字符 `-`；
3. 严格区分大小写，按字符序比较（`StringComparison.Ordinal`）。

示例：`shake`、`play_sound`、`voice-line-2` 合法；`Shake`、`2shake`、`playSound` 非法。

> `mode` 选项的合法取值（`appearance`、`persistence`、`disappearance`）为全小写。词法层 `ModeToken` 允许首字母大写或小写，以便将 `Appearance` 等大小写不匹配的写法交给语义层报告 `Contract` 诊断（见 [上下文约束 C6](Contextual%20Constraints.md#c6-阶段选项-mode)）。

### 2.2 字面量值（`value`）

| 类别 | 书写规则 | 示例 |
| --- | --- | --- |
| 字符串 | 双引号 `"` 界定；转义仅支持 `\"`（双引号）与 `\\`（反斜杠） | `"ui_warning"`、`"Captain \"Nova\""` |
| 数值 | 可选负号 `-`、至少一位整数，以及可选 `.` 加至少一位小数 | `42`、`-3`、`0.35`、`1.0` |
| 布尔 | 全小写 `true` 或 `false` | `true`、`false` |

词法阶段不解析数值目标类型：整数/浮点范围、拒绝小数传给 `Int` 等均属于契约校验（见 [上下文约束](Contextual%20Constraints.md)）。词法不接受科学计数法（如 `1e3`）、前导小数点（`.5`）或末尾小数点（`1.`）。

### 2.3 空白处理

- 正文 `content` 中的空白原样保留并计入字符数。
- 标签内部各词法单元（如 `type`、`:`、`=`、`,`、`(`、`)` 与 `|` 选项）之间允许任意空白（`Character.WhiteSpace`）。

## 3. 语法结构

### 3.1 块标签与选项

开始标签可按需携带属性列表（`:` 引导）与选项（`|` 引导）：

```xml
<type>
<type : attr = value, attr = value>
<type | scope = integer>
<type | mode = appearance>
<type : attr = value | scope = integer | mode = disappearance>
```

- 属性列表多项以英文逗号 `,` 分隔，键值之间使用 `=`。
- `scope` 与 `mode` 均由 `|` 引导，跟在属性列表（或单标记方法/参数）之后。每个选项最多出现一次，顺序任意；未知或重复的选项会在 `|` 处退出选项循环并交由语法恢复处理。
- 结束标签固定为 `</type>`，不能携带属性、方法、`scope` 或 `mode`。

### 3.2 单标记

```xml
<type : func>
<type : func(value)>
<type : func(param:value, param:value)>
<type : func(param:value, param:value) | scope = integer | mode = appearance>
```

- `func` 必填；参数列表整体可省略，无参数时**必须省略括号**（`<type : func()>` 非法）。
- 若出现圆括号参数列表，只能二选一（禁止混用）：
  - **单值形式**：单个 `value`，不写参数名（合法性见 [上下文约束 C4](Contextual%20Constraints.md#c4-单标记函数契约)）。
  - **具名形式**：一个或多个 `param:value`，以 `,` 分隔，键值之间使用 `:`。

### 3.3 内容与保留字符

正文中 `<`、`>`、`&` 为语法保留字符，规范转义序列为：

| 原字符 | 转义序列 | 示例 |
| --- | --- | --- |
| `<` | `&<` | `温度 &< 0°C` |
| `>` | `&>` | `能量 &> 80%` |
| `&` | `&&` | `R&&D 终端` |

> **当前实现说明（2.1.0）**：`SyntaxParser.ParseDocument` 识别到 `&<`、`&>`、`&&` 时会跳过 `index += 2` 以抑制词法诊断，但**不会执行反转义替换**——`FormalisedText` 与绑定正文范围中仍保留双字符序列。未转义的 `>` 或孤立 `&` 会记录 `Lexical` 诊断并继续保留字符。

除保留字符外，其余 Unicode 字符均可直接作为内容。

## 4. 完整示例

```xml
<shake : intensity = 0.5>
    soft <shake : intensity = 14><color=#FF9F43><b>HARD SHAKE</b></color></shake> soft
</shake>
<typer : speed = 16 | mode = appearance>Hello, <typer : pause(0.4) | mode = appearance>welcome to Text Pipeline.</typer>
<probe : mark("checkpoint") | scope = 1>
```

> 开启富文本时，TMP 在输入解析阶段已消费 `<color=#FF9F43>` 与 `<b>` 等原生标记。语法解析器读取 TMP 产生的字符流，原文投影则在 `FormalisedText` 中原样保留这些标记。

## 5. EBNF

```ebnf
(* ---------- 基础字符 ---------- *)
any-character        ::= ? any Unicode scalar value ? ;
lowerletter          ::= "a" | ... | "z" ;
letter               ::= "A" | ... | "Z" | lowerletter ;
digit                ::= "0" | ... | "9" ;
space                ::= ? char.IsWhiteSpace ? ;

(* ---------- 词法单元 ---------- *)
name                 ::= lowerletter { lowerletter | digit | "_" | "-" } ;
mode-name            ::= letter { lowerletter | digit | "_" | "-" } ;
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
mode-part            ::= "|" "mode" "=" mode-name ;
options              ::= scope-part [ mode-part ] | mode-part [ scope-part ] ;
prop-list            ::= param "=" value { "," param "=" value } ;
single-markup-params ::= value | ( param ":" value { "," param ":" value } ) ;

(* ---------- 块标签与单标记 ---------- *)
block-start          ::= "<" type [ ":" prop-list ] [ options ] ">" ;
block-end            ::= "<" "/" type ">" ;
block                ::= block-start { element } block-end ;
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

> 实现备注：`MarkupGrammar.TagTail` 只读取一次冒号后的成员名。跳过空白后若遇到 `=` 则按属性列表解析；否则按方法调用解析。属性缺值或语法失败时直接进入恢复流程，不回溯重试。
