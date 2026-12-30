# 注册、语义绑定与参数调用优化方案

对应[后处理总方案](postprocess-refactor-plan.md)。第 2 节记录改造前的行为，第 4 节说明当前实现。

## 1. 优先解决什么

**注册时汇总声明，语义分析时绑定方法实参，Build 创建实例后读取属性初值。** 保留特性声明、启动时的反射发现和委托编译。Build 和执行阶段直接使用绑定结果。

三个阶段的成本要分别看。

| 时机 | 已有证据 | 能据此作出的决定 |
|---|---|---|
| 启动或显式重新注册 | [Editor 微基准](../benchmarks.md)中，重建测试程序集约 6.4 ms、5070 次分配 | 单独记录冷启动。正常换文不重建注册表，启动成本不能计入每次更新 |
| 每次换文 | [Windows Player 第 2 轮](../experiments/player/player2-perf.txt)中，密集标签的 Semantic 为 202.9 µs，约占 16.7%。长纯文本为 4.6 µs | 优先测标签密度和每标签参数数量。Semantic 同时包含候选归属、诊断和范围计算，不能把整段时间都算成注册表查找 |
| 每次方法调用、每段效果或协程恢复 | Editor Mono 命名调用 963.9 ns、2 次分配，复用位置数组的调用 443.4 ns、0 次分配。读取 float 的 Get 为 292.4 ns、1 次分配 | 重点比较参数重排与属性快照。两条调用路径的差额不代表换文收益。现有 lift 样本没有方法标记，也没有跨帧等待 |

数据来自不同夹具，不能相加。五组完整更新样本继续作为回归基线，需要另外补有属性、有方法和多次恢复的样本。

## 2. 重构前的实现

| 入口 | 原有行为 | 原有重复工作或边界 |
|---|---|---|
| [MarkupRegistry.RegisterMarkups](../../Runtime/Postprocess/Registry/MarkupRegistry.cs) | 默认在场景加载前扫描 Assembly-CSharp 和运行时程序集，也支持显式指定程序集。过滤抽象类型、接口、开放泛型定义和非 Sink。类型加载部分失败时保留可加载类型 | 显式重建先清空静态表。标签、属性、方法及分类型委托分表存储，一个成员的元数据分散在多张表中 |
| RegisterProperties、RegisterMethods、RegisterParams | 校验特性和 CLR 类型，生成属性读写与方法调用委托。属性须可读写且无索引，方法须返回 void | 属性委托按类型分表，方法参数信息和调用委托分开保存 |
| [SemanticAnalyzer](../../Runtime/Postprocess/Parsing/SemanticAnalyzer.cs) | 判定标签归属、作用域、方法、参数名、重复值、类型和必填项，使用不变区域性转换数值。已转换的值进入 [MarkupBinding](../../Runtime/Postprocess/Parsing/SemanticModel.cs) | 逐项查声明，检查默认值和缺失项时还会扫描声明。当前结果以名称和值保存，Build 仍需恢复到调用顺序 |
| [ExecutionPlanBuilder](../../Runtime/Postprocess/Planning/ExecutionPlanBuilder.cs) | 读取实例属性初值，为方法段准备位置参数和调用目标 | 仍依赖当前注册表，重新注册可能影响此前分析的结果 |

迁移重点是消除 Build 对当前注册表的依赖。语法解析器、TMP 排版和正式字符绑定的职责保持不变。

## 3. 行为约束

1. **先判断归属。** 只注册 wave 时，`<unknown><wave>Hello</wave></unknown>` 生成 `<unknown>Hello</unknown>`。外层的起止标记原样保留，Wave 只覆盖 Hello。未知单标记也原样保留，不产生未注册错误。
2. **归属与有效性分开。** 已注册标签的未知方法、重复参数、非法作用域或类型错误产生诊断。仍剔除归属已确认的标记，保留正文和子节点，无效块不建立新配置或路由。删除表、诊断顺序和用于原文定位的输入坐标保持一致。
3. **按当前标签独立校验。** `allowDefault = false` 要求本标签显式给出非默认值。缺失、空字符串、false、整数零和浮点零分别按其声明类型判断。不能从外层补足必填项。只有校验通过后才合并同键可选配置。
4. **类型转换维持现有文法。** int 与 float 按声明类型分别校验，整数目标拒绝小数，浮点拒绝非有限值。名称按现有规则匹配。单个无名参数仅在方法只有一个 CLR 形参且该形参标有 MarkupParam 时映射。没有 MarkupParam 特性的形参保留其位置和默认值，不向命名输入开放。缺省形参优先使用 CLR 声明默认值，否则使用对应类型默认值。
5. **区分输入错误与注册冲突。** 同一标签内重复提供参数仍由语义分析诊断。同一批注册中出现名称冲突时直接报错，不能按扫描顺序选取先注册或后注册的声明。

## 4. 声明和绑定的实现

### 4.1 把一个声明需要的信息放在一起

每批注册为每个具体 Sink 类型创建一个只读的 `MarkupDeclaration`。所有别名指向同一对象。Registry 只维护两个全局索引，分别按标签名和 Sink 类型查询声明。删除旧的分散查询接口，调用方改从声明读取成员。这是一次允许破坏兼容性的 API 变更。

| 声明层级 | 保存的信息 |
| --- | --- |
| `MarkupDeclaration` | `SinkType`、全部标签名 `Names`、`Property[]` 和 `Method[]` |
| `Property` | 名称、`MarkupDataType`、`AllowDefault`、`Func<object, object> Getter` 和 `Action<object, object> Setter` |
| `Method` | 名称、编译后的调用委托和按 CLR 形参顺序排列的 `Parameter[]` |
| `Parameter` | 位置、CLR 类型、缺省值，以及标注了 `MarkupParam` 时的公开名称、数据类型和 `AllowDefault` |

属性、方法和参数使用声明内的结构体数组，按名称线性查找，不为每个声明或方法维护字典。底层数组仅供内部维护，对外提供只读访问，发布后不再修改。统一的 `object` 委托让调用方无需按类型强转属性声明。读取值类型会装箱，写回时会拆箱，语义校验和转换仍依据 `MarkupDataType`。

**重新注册。** 每次重建生成新声明和两个配套索引，校验通过后一起发布。一次语义分析始终读取同一批声明。已有绑定直接持有原声明，重新注册后仍能构建和执行。同一棵 AST 再次分析时使用新声明。旧声明及委托在无人引用后由 GC 回收。静态注册表不持有宿主、网格、段或 Sink 实例。

### 4.2 让方法参数在绑定时就位

以声明顺序为 `duration, count` 的方法为例，假设 count 的 CLR 默认值为 1。调用者先写 count 再写 duration 时，绑定结果仍按 duration、count 排列。调用者仅提供 duration 时，第二个位置保留 1。校验缺失必填参数时要查看显式提供记录，不能根据填充后的数组推断。

1. 按候选找到契约，记录实际剔除区间。无效候选继续走现有恢复与诊断路径。
2. 对每个有效节点按名称找到声明位置。用该位置检查重复、类型和默认值限制，每个输入只转换一次。在同一次遍历中记录哪些位置由本标签提供。
3. 语义分析补齐所有缺省形参，保存方法声明和完整的 `object[]`。块只保存显式属性覆盖项，区分省略和显式指定默认值。绑定按 `NodeId` 存在语义结果中，AST 不增加执行字段。
4. Build 为已绑定的方法关联 Sink 实例、锚点和输入顺序，交给 `MethodSegment`。Sink 到达指令时触发一次。跨帧等待与重绘不得重放副作用。无参数可共享空数组，有参调用不能跨并发调用共享可变数组。

例如 `mixed-params` 有四个 CLR 形参，只有第三个以 `tag` 公开。分析 `<regall-alias:mixed-params(tag:"hello")>` 后得到 `[0, null, "hello", 99]`。Build 和执行阶段无需再次匹配名称、填充默认值或重建参数数组。

### 4.3 分离配置与运行状态

| 数据 | 初值和可见范围 | 谁负责清理 |
|---|---|---|
| Config | 默认值叠加最近同键祖先的可选值，再加当前显式覆盖。每个正文段持有固定配置 | 构建时退出内层恢复外层配置，运行时只读 |
| SegmentState | Sink 按执行单元保存独立进度与速度。静态效果无需创建 | 对应执行单元退出后清理 |
| SinkState | 本次文本内同一实例有意共享的数据，同轮多次进入只推进一次实例时钟 | 随实例释放，不跨刷新复用 |

语义分析不创建 Sink。Build 按 `(Type, Scope, Mode)` 创建实例，在首次需要正文配置时遍历绑定声明的 `Properties`，通过 Getter 读取一次实际初值。以此为基线，依次叠加最近同键祖先的配置和当前块显式覆盖。整个过程无需查询 Registry 或调用 Setter。

例如 Wave 实例的 `speed` 初值为 4。外层显式指定 2 时，同键内层省略该属性会继承 2。切换到新的 Scope 后使用新实例的初值 4。

## 5. 验收与取舍

| 覆盖面 | 现有回归入口 | 需要补的证据 |
|---|---|---|
| 注册与冲突 | [MarkupRegistryTests](../../Tests/Editor/Registry/MarkupRegistryTests.cs) | 验证别名与类型查询返回同一声明、对外只读、重名报错。重新注册后，旧绑定仍能构建并调用原方法，同一 AST 重新分析使用新声明 |
| 语义与诊断 | [SemanticAnalyzerTests](../../Tests/Editor/Parsing/SemanticAnalyzerTests.cs) | 对比新旧模型的剔除表、诊断顺序、范围、值和有效性。覆盖倒序命名、缺省形参、必填项、无效外层及同位置多条指令 |
| 状态隔离 | [TextSegmentSchedulingTests](../../Tests/Editor/Execution/TextSegmentSchedulingTests.cs) | A 的配置速度为 2，运行中改到 3，跨等待后仍为 3。B 为 5，A 的配置仍为 2。取消、异常和清理后刷新文本，新实例从 2 开始 |
| 开销归因 | [MarkupRegistryPerformanceTests](../../Tests/Editor/Performance/MarkupRegistryPerformanceTests.cs) 和 [完整更新夹具](../../Tests/Runtime/Performance/TextUpdatePerformanceTests.cs) | 分开测注册、转换、命名与位置调用、同步快照和多次恢复。记录调用数、分配次数、分配字节和总耗时，区分 Editor 与 Player |

验收时分别统计名称解析、输入转换、参数数组创建和属性初值读取次数。Build 和执行阶段不再解析参数名或重建位置数组。每个需要正文配置的实例只读取一次属性基线。

比较首次绑定和整次换文的耗时与分配，单独记录 `object` 委托的装箱成本。历史基准只用于对照。
