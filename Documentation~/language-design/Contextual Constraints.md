# 上下文约束（Contextual Constraints）

> 规范导航：[词法与语法](Lexical%20Structure.md) · [上下文约束](Contextual%20Constraints.md) · [语义](Semantics.md) · [错误处理](Error%20Handling.md) · [返回总索引](../index.md)

本文补充 [词法与语法](Lexical%20Structure.md)，定义无法仅由上下文无关文法表达的合法性约束。运行时属性值形成、实例与顺序语义见 [语义](Semantics.md)；失败后的容错与诊断见 [错误处理](Error%20Handling.md)。

## 术语

- **标签类型（`type`）**：`block-start` 或 `single-markup` 中的 `type`，按原名在 `MarkupRegistry` 中判断归属。未注册的标记保留原文，不检查其契约。
- **属性契约**：由 Sink 类上 `[MarkupProperty]` 声明的可接受属性名、`MarkupDataType` 及 `allowDefault` 规则。
- **函数契约**：由 Sink 类上 `[MarkupMethod]` 与参数上 `[MarkupParam]` 声明的方法名、参数名、`MarkupDataType` 及 `allowDefault` 规则。

## 约束清单

### C1. 块标签匹配

对每个**显式闭合**的块 `B`，结束标签的 `type` 必须与开始标签完全相等：

```text
type(B.start) = type(B.end)
```

所有符合文法的块均先入栈，配对与注册表、属性和 scope 无关。失配、孤立结束标签及缺失结束标签均属于结构错误，按 [错误处理](Error%20Handling.md) 的 E5 执行 HTML 风格栈式恢复。

### C2. 属性名与参数名唯一性

同一个 `prop-list` 或同一个单标记参数列表中，同一名称不得重复出现：

```xml
<wave : speed = 1, speed = 2>text</wave>   <!-- 保留两个属性，报告 Contextual，跳过本块效果 -->
```

禁止采用“后者覆盖前者”的宽容解释。

### C3. 块标签的属性契约与值校验

1. 仅对已注册标签检查下列约束。失败时剔除本块标记，保留正文和子节点，不继承本块的属性和作用域。
2. 每个属性名必须存在于该标签类型的 `[MarkupProperty]` 契约中（未声明属性记录 `Contextual` 诊断）。
3. 属性值必须与 `MarkupDataType` 严格匹配（否则记录 `Contract` 诊断）：
   - `String`：必须是 `quoted-string`。
   - `Boolean`：必须是 `true` 或 `false`。
   - `Int`：必须是 `number`，且能以 `NumberStyles.AllowLeadingSign`（`InvariantCulture`）解析为 `Int32`——**拒绝 `1.5` 等小数及溢出值**。
   - `Float`：必须是 `number`，且能解析为有限的 `float`（拒绝 `NaN` / `Infinity`）。
4. 显式 `scope` 必须为 `Int32` 范围内的非负整数（否则记录 `Contract` 诊断）。
5. 标注 **`allowDefault = false`** 的属性必须在**当前标签**中显式填写，且**不能填写类型默认值**（否则记录 `Contract` 诊断）：

| `MarkupDataType` | 被视为“默认值”并被拒绝的字面量 |
| --- | --- |
| `String` | `""`（空字符串） |
| `Int` | 解析值为 `0`（如 `0`、`00`、`-0`） |
| `Float` | 解析值为 `0f`（如 `0`、`0.0`、`-0.0`） |
| `Boolean` | `false` |

> 说明：`allowDefault = true`（默认）时，省略属性或显式传入上述默认值均为合法。

### C4. 单标记函数契约

1. 已注册标签的单标记中，`func` 必须已由对应 `type` 的 `[MarkupMethod]` 声明（否则记录 `Contextual` 诊断）。
2. 具名形式中，每个参数名必须存在于该函数 `[MarkupParam]` 契约中且不得重复。
3. **单值形式** `<type:func(value)>` 仅在方法**总参数数量恰好为 `1` 且该唯一参数标注了 `[MarkupParam]`** 时合法（见 `MarkupRegistry.GetSingleParameterName`）。参数为零、多于一个、或该唯一参数未标注 `[MarkupParam]` 时，均记录 `Contextual` 诊断。
4. 类型匹配与 `allowDefault = false` 约束（禁止省略、禁止显式默认值）同时适用于具名形式与单值形式，判定标准与 C3 相同。

```xml
<typer : pause(0.4)>              <!-- 合法：pause 仅声明一个标注参数 seconds -->
<typer : pause(seconds:0.4)>      <!-- 合法：具名形式 -->
<audit : mark>                    <!-- 合法：message 允许默认 -->
<wave : play("alarm")>            <!-- 非法：play 声明了多个参数 -->
```

### C5. 标识符比较

`type`、`func`、`param` 均必须符合 [词法与语法](Lexical%20Structure.md) 的 `name` 产生式，并按 `StringComparison.Ordinal` 完全相等比较，不得做大小写归一化。


阶段选项 `mode` 必须是 Appearance、Persistence 或 Disappearance。省略时取 Persistence，每个标签独立选择。
