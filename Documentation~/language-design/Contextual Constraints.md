# 上下文约束（Contextual Constraints）

> 规范导航：[词法与语法](Lexical%20Structure.md) · [上下文约束](Contextual%20Constraints.md) · [语义](Semantics.md) · [错误处理](Error%20Handling.md) · [返回总索引](../index.md)

本文补充 [词法与语法](Lexical%20Structure.md)，定义无法仅由上下文无关文法表达的合法性约束。运行时语义见 [语义](Semantics.md)；失败后的容错与诊断见 [错误处理](Error%20Handling.md)。

## 术语

- **标签类型（`type`）**：`block-start`、`block-end` 或 `single-markup` 中的 `type`，按原名在当前 `MarkupRegistry` 批次中判断归属。未注册标记原样保留，不执行契约校验。
- **属性契约**：由 Sink 类上 `[MarkupProperty]` 声明的名称、`MarkupDataType` 与 `allowDefault` 规则。
- **函数契约**：由 Sink 类上 `[MarkupMethod]` 与参数上 `[MarkupParam]` 声明的方法名、参数名、`MarkupDataType` 与 `allowDefault` 规则。

## 约束清单

### C1. 块标签匹配

对每个**显式闭合**的块 `B`，结束标签的 `type` 必须与开始标签按字符序完全相等：

```text
type(B.start) = type(B.end)
```

所有文法成立的块一律先入栈，配对与注册表、属性、`scope`、`mode` 均无关。失配、孤立结束标签及缺失结束标签按 [错误处理 E5](Error%20Handling.md#e5-块不匹配与缺失结束标签栈式恢复) 执行栈式恢复。

### C2. 属性名与参数名唯一性

同一个 `prop-list` 或同一个单标记参数列表中，同一名称不得重复出现：

```xml
<wave : speed = 1, speed = 2>text</wave>   <!-- 报告 Contextual，剔除本块标记并跳过本块效果 -->
```

禁止采用“后者覆盖前者”的解释。

### C3. 块标签的属性契约与值校验

1. 仅对已注册标签检查下列约束。校验失败时仍剔除本块标记，保留正文和子节点，但本块不参与路由、属性继承或作用域设置。
2. 每个属性名必须存在于该标签类型的 `[MarkupProperty]` 声明中（否则记录 `Contextual`）。
3. 属性值必须与 `MarkupDataType` 严格匹配（否则记录 `Contract`）：
   - `String`：必须为 `quoted-string`。
   - `Boolean`：必须为 `true` 或 `false`。
   - `Int`：必须为 `number`，且能以 `NumberStyles.AllowLeadingSign`（`InvariantCulture`）解析为 `Int32`（拒绝小数与溢出值）。
   - `Float`：必须为 `number`，且能解析为有限的 `float`（拒绝 `NaN` / `Infinity`）。
4. 显式 `scope` 必须能以 `NumberStyles.None` 解析为 `Int32` 范围内的非负整数（否则记录 `Contract`）。
5. 标注 `allowDefault = false` 的属性必须在**当前标签**中显式填写，且不能填写下表所示的类型默认值（否则记录 `Contract`）：

| `MarkupDataType` | 被拒绝的默认值字面量 |
| --- | --- |
| `String` | `""`（空字符串） |
| `Int` | 解析值为 `0`（如 `0`、`00`、`-0`） |
| `Float` | 解析值为 `0f`（如 `0`、`0.0`、`-0.0`） |
| `Boolean` | `false` |

> `allowDefault = true`（默认）时，省略属性或显式传入默认值均合法。

### C4. 单标记函数契约

1. 已注册标签的单标记中，`func` 必须已由对应 `type` 的 `[MarkupMethod]` 声明（否则记录 `Contextual`）。
2. 具名形式中，每个参数名必须存在于该函数 `[MarkupParam]` 声明中且不得重复（否则记录 `Contextual`）。
3. **单值形式** `<type : func(value)>` 仅在方法**总形参数量恰好为 `1` 且该唯一形参标注了 `[MarkupParam]`** 时合法（见 `MarkupDeclaration.Method.SingleParameterName`）。其他情况均记录 `Contextual`。
4. 类型匹配与 `allowDefault = false` 约束（禁止省略、禁止显式默认值）同时适用于具名形式与单值形式，规则同 C3。

```xml
<typer : pause(0.4)>              <!-- 合法：pause 仅有一个标注参数 seconds -->
<typer : pause(seconds:0.4)>      <!-- 合法：具名形式 -->
<probe : mark>                    <!-- 合法：message 允许默认 -->
<wave : play("alarm")>            <!-- 非法：play 声明了多个参数 -->
```

### C5. 标识符比较

`type`、`func`、`param` 均必须符合 [词法与语法](Lexical%20Structure.md) 的 `name` 规则，并按 `StringComparison.Ordinal` 比较，不做大小写归一化。

### C6. 阶段选项 `mode`

显式 `mode` 必须与全小写的 `appearance`、`persistence` 或 `disappearance` 按 `StringComparison.Ordinal` 完全相等，否则记录 `Contract` 诊断并跳过本标记绑定。只有省略 `mode` 时才采用当前标签名称的声明默认值。每个标签最多出现一次 `mode` 与一次 `scope`，顺序任意。
