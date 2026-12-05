# RocoRecorder Studio —— UI 排版与数据编辑器 需求分析（v0.2）

> 状态：关键决策已确认（2026-12-05），待进入 E1。
> 关联：`阶段二-精灵图鉴-需求分析.md`、`阶段二-实施记录.md`、`阶段一-录屏模块-技术方案.md`。
> 定位：面向作者/维护者的**离线桌面制作工具**，用来改 RocoRecorder 的界面样式与布局、录入图鉴数据、替换精灵图片；不是给最终用户的功能，也不随录屏程序一起发布。

---

## 0. 结论摘要

先做“能安全改、能立刻看、能一键应用”的三件事，而不是做通用 WPF 设计器：

1. **UI 可配置化**：把颜色、字号、间距、圆角、列表宽度、区块坐标/尺寸等从 XAML 硬编码中抽成 `theme@1` / `layout@1` 配置；程序启动时读取，坏配置自动回退默认值。
2. **Studio 编辑器**：独立 WPF 程序，左侧区块树/数据树，中间宿主真实控件的实时预览，右侧属性/表单，底部校验与日志。
3. **安全应用**：所有改动先写工作副本，校验通过后备份旧文件、原子替换到发布目录；支持差异查看与一键回滚。

推荐推进顺序（按依赖与风险，不按“看起来最酷”）：

> **E0 需求（本文件） → E1 应用侧配置化 → E2 Studio 骨架与预览 → E3 数据录入 → E4 图片替换 → E5 主题编辑 → E6 布局编辑 → E7 发布/回滚 → E8 打磨**

其中 E3/E4 可以提前到 E5/E6 之前做，因为它们风险低、能立刻减少手工改 JSON/图片的痛苦；E5/E6 依赖 E1 的配置契约，E7 依赖前面所有阶段。

### 0.1 已确认决策（2026-12-05）

| 项 | 结论 |
|---|---|
| 产品形态 | 独立 `RocoRecorder.Studio`，仅维护者使用，不随主程序发布 |
| 布局粒度 | **区块级自由画布**：卡片可拖拽/缩放，卡片内部仍自动排版；不做逐控件自由画布 |
| 画布范围 | **整个图鉴页**：左侧列表卡 + 右侧 hero/特性/进化/变体/技能/来源卡片都在画布上 |
| 窄窗适配 | **980 宽用流式兜底**：1100 宽走自由画布；窄于阈值时回退到当前流式布局 |
| 第一步 | E1 应用侧配置化先行 |
| 主题范围 | 图鉴 + 外壳；录制页只做颜色/字号，不改布局 |
| 数据策略 | 编辑当前数据副本 + 应用前备份；官方更新时人工合并（v2 再评估 overlay） |
| 需求基线 | 本文档 v0.2 作为 E1 的基线 |

---

## 1. 背景与问题

当前改一次图鉴 UI 的实际流程是：

1. 改 `CompendiumView.xaml` 里的颜色、间距、区块顺序；
2. 改 `CompendiumView.xaml.cs` 里的绑定/生成逻辑；
3. `dotnet build`；
4. `dotnet publish` 单文件；
5. 手动复制/覆盖发布目录，容易漏 `data/` 或留下旧 exe；
6. 想换一张精灵图，还要用脚本压成 256×256 PNG，再检查透明边。

数据侧同样原始：`compendium.json` 由 Python 转换器生成，改一个技能/学习表要手改 JSON；新增变体要同时维护 `variants`、`speciesId`、`forms` 的对应关系，容易漏。

| 痛点 | 现状 | 希望 |
|---|---|---|
| 改视觉 | 改 XAML + 重编译 | 在预览里改，立刻生效 |
| 改布局 | 改 Grid/列宽/顺序，重编译 | 拖区块顺序、改宽度、隐藏区块，实时预览 |
| 录数据 | 手改 JSON / 改 Python 脚本 | 表单录入、表格编辑、即时校验 |
| 换图片 | 手工裁剪/缩放/覆盖 | 拖入图片，裁剪、去透明边、批量替换、预览 |
| 发布 | 手动复制，容易旧版/漏文件 | 一键校验 + 备份 + 原子发布 + 回滚 |

---

## 2. 目标与非目标

### 2.1 目标

1. **不写代码改图鉴视觉**：颜色、字体层级、间距、圆角、卡片样式、列表宽度，以及整个图鉴页的卡片位置/尺寸（区块级自由画布）。
2. **不手改 JSON 录数据**：精灵、变体、技能、学习表的新增/修改/删除，带完整校验。
3. **图片拖入即替换**：PNG/JPG，裁剪为方形、透明背景、输出 256×256，预览 44/96/190 三个实际尺寸。
4. **所见即所得**：预览宿主直接加载真实的 `CompendiumView`（后续可扩展 `RecorderView`），不是另画一套假 UI。
5. **安全发布**：工作副本编辑 → 校验 → 备份 → 原子应用；失败可回滚，不破坏当前可用的发布版。
6. **可追溯**：每次应用生成变更摘要（改了哪些文件/多少条数据/哪些 token），并能查看 diff。

### 2.2 非目标（v1 明确不做）

- 不做逐控件自由画布：v1 自由画布只到**区块/卡片级**，卡片内部仍自动排版；不做任意 WPF 控件属性编辑，不写 XAML、不生成 C#。
- 不做“只支持 1100、980 碎裂”的布局：980 宽必须回退到可用的流式布局。
- 不碰录制链路：不编辑 Capture/Input/编码参数/热键/托盘逻辑；录制页 v1 只允许主题色与字号，不允许改控件顺序。
- 不做在线抓取、自动更新数据、AI 生图/自动抠图。
- 不做多人协作、云同步、账号体系。
- 不做精灵图鉴的搜索/筛选业务逻辑（那是主程序 T13 的事）。
- 不做安装包/自动升级（Studio 先以绿色目录/单文件形式给维护者用）。

---

## 3. 用户与场景

目标用户只有作者本人和少数维护者，单人本地使用，中文界面，不需要登录。

| 编号 | 场景 | 描述 | 优先级 |
|---|---|---|---|
| S1 | 调图鉴详情 | 把技能表移到进化链前、列表宽度 356→320、雷达高一点、换主色，并在 1100/980 两个宽度预览 | P0 |
| S2 | 录入精灵 | 新增一只精灵/一个变体，填属性、种族值、特性、进化、描述，挂学习表 | P0 |
| S3 | 批量改数据 | 给一批精灵改属性、补别名、替换某个技能引用 | P1 |
| S4 | 换立绘 | 拖入新图，裁成方形，去透明边，输出 256 PNG，预览列表/详情效果 | P0 |
| S5 | 发布 | 一键写入 `artifacts/t12/publish`，自动备份旧 `data/` 与 `ui/`，失败回滚 | P0 |
| S6 | 回退 | 发现改坏了，选上一次备份恢复，或撤销最近 N 步 | P0 |
| S7 | 对照参考图 | 在预览旁打开参考截图，按像素对齐间距/字号（人工对照，不做自动比对） | P2 |

---

## 4. 产品形态与关键决策

### 4.1 形态：独立 Studio，而不是主程序里的隐藏模式

- 新增独立项目 `src/RocoRecorder.Studio/`（WPF，`net8.0-windows10.0.19041.0`，x64），加入现有解决方案。
- 仅维护者使用，不随 `RocoRecorder.exe` 发布，不增加最终用户的包体。
- 复用现有程序集：`RocoRecorder.Data`（实体/校验）、`RocoRecorder.Compendium`（真实详情控件）、`RocoRecorder.Recorder`（主题资源/录制页预览，后续）。
- 不建议做成 Web 编辑器：预览必须宿主真实 WPF 控件，Web 只能做“近似复刻”，会逐渐失真。

### 4.2 关键决策：运行时配置，而不是改 XAML

| 方案 | 做法 | 问题 |
|---|---|---|
| A. 编辑器改 XAML | 解析/替换 XAML 文本，重编译 | 极易破坏绑定/资源，无法实时预览，Git diff 噪声大 |
| B. 运行时配置（推荐） | 主程序启动读 `ui/theme.json` + `ui/layout.json`；编辑器只写配置 | 需要先做 E1 的配置化，但稳定、可回退、可预览 |
| C. 生成 C# | 代码生成 | 调试困难，版本耦合严重 |

**结论：选 B。** 编辑器不生成 XAML/C#；主程序负责把配置映射到现有控件。E1 必须先落地，否则 E3–E6 都是空中楼阁。

### 4.3 工作区：发布目录或源码目录

Studio 打开一个“工作区”，二选一：

- **发布目录**（日常）：`artifacts/t12/publish/`，直接改 `data/`、`ui/`，用于快速出效果。
- **源码目录**（开发）：`src/RocoRecorder.App/`，改 `data/`、`ui/`，随 Git 提交；不碰 XAML。

工作区必须包含：

```text
RocoRecorder.exe          # 仅发布目录需要
data/compendium.json
data/icons/*.png
ui/theme.json             # E1 新增
ui/layout.json            # E1 新增
```

### 4.4 布局编辑的粒度：区块级自由画布（已确认）

自由画布只作用于**整个图鉴页**，拖拽对象是“卡片”，不是卡片里的每个文字：

- 画布卡片：`list`（物种列表）、`hero`（立绘/名称/描述/雷达/总种族值）、`abilities`、`evolution`、`variants`、`skills`、`source`。
- 卡片可拖拽、缩放、调整 z-order、锁定、显示/隐藏；卡片内部（文字、图标、雷达、表格）继续自动排版。
- 画布坐标以图鉴内容区左上角为原点；设计尺寸由 E1 实测 1100×760 主窗口下的内容区得出（约 878×688），写入 `layout.json`，Studio 读取该值，不硬编码。
- 吸附：默认 8px 网格 + 卡片边缘/中心对齐辅助线；可按住 Alt 临时关闭吸附。
- 允许重叠，但重叠加警告并显示 z-order；不阻止（有些叠层设计是故意的）。
- 列表卡默认锁定尺寸但可移动；hero 卡不可删除，只能隐藏/移动。

窄窗规则（已确认）：

- 图鉴内容宽度 ≥ `canvas.width - 24` 时使用自由画布（对应主窗口约 1100 宽）。
- 小于该阈值时**整体回退到当前流式布局**（980 宽走这一套），自由画布坐标不生效；回退布局使用内置顺序与尺寸，保证可用。
- E1 的 `--layouttest` 必须同时验证“宽屏画布”和“980 流式兜底”两条路径。

### 4.5 数据安全：工作副本 + 原子应用

- 打开工作区后，Studio 在内存/临时目录维护**工作副本**，不直接写源文件。
- “保存草稿”写到 `ui/.draft/` 或 `data/.draft/`；“应用”才写正式目录。
- 应用流程：校验 → 写临时目录 → 备份旧文件到 `.studio/backups/{yyyyMMdd-HHmmss}/` → 原子替换 → 复读校验 → 失败自动回滚。
- 检测 `RocoRecorder.exe` 是否在运行；运行中提示先关闭，避免文件锁。

---

## 5. 功能需求

编号：`FR-W` 工作区、`FR-P` 预览、`FR-D` 数据、`FR-I` 图片、`FR-T` 主题、`FR-L` 布局、`FR-A` 应用、`FR-U` 撤销。

### 5.1 工作区与项目

**FR-W-01 打开工作区（P0）**
- 选择发布目录或源码目录；自动识别 `data/compendium.json`、`ui/theme.json`、`ui/layout.json`。
- 记住最近 5 个工作区；显示当前工作区、数据版本、图标数量、配置版本。
- 缺文件时给出“从默认值创建”的选项，不直接报错退出。

**FR-W-02 兼容性检查（P0）**
- 校验 `compendium@1`、`theme@1`、`layout@1` 的 schema 版本。
- 检查 Studio 版本与主程序配置版本是否匹配；不匹配时只读打开并提示升级。

**FR-W-03 草稿与自动保存（P0）**
- 数据/图片/主题/布局改动进入草稿；每 60 秒自动保存草稿。
- 关闭时若有未应用改动，提示“保存草稿 / 放弃 / 取消”。

**FR-W-04 最近操作与日志（P1）**
- 记录每次打开、保存、应用、回滚的时间与结果；日志可复制。

### 5.2 实时预览

**FR-P-01 真实控件预览（P0）**
- 宿主真实 `CompendiumView`（及共享主题资源），不另写模拟 UI。
- 预览宽度至少支持 1100×760（默认窗口）与 980×620（最小窗口）两档；可切换。
- 预览区可滚动；不缩放文字（1:1），避免“看起来对、实际不对”。

**FR-P-02 预览刷新（P0）**
- 主题/布局改动 ≤100 ms 内刷新；数据改动保存后手动“刷新预览”。
- 刷新不重建整个窗口，避免闪烁/丢选中项。

**FR-P-03 预览定位（P1）**
- 点击左侧区块树，滚动到对应区块并高亮 1 秒。
- 支持“只预览当前区块”的聚焦模式。

**FR-P-04 录制页预览（P2）**
- v1 只做主题色预览；不开放录制页布局编辑，避免碰坏录制链路。

### 5.3 数据录入（精灵/技能/学习表）

**FR-D-01 精灵列表与检索（P0）**
- 左侧树/列表展示全部形态，按物种分组；支持按 id、编号、中文名、别名搜索。
- 显示“物种/形态/变体”关系，避免把变体误当新物种。
- 选中后右侧表单编辑；支持多选做批量操作（P1）。

**FR-D-02 精灵表单（P0）**
- 分组：身份（id/dexNo/name/nameEn/baseName/formName/aliases）、属性、种族值、特性、进化、变体、描述、图片、来源。
- 必填：id、dexNo、name、至少 1 个属性；种族值 0–255；id 全局唯一。
- 字段旁显示“当前值/默认值/未知”，缺省不强制填。
- 保存时即时校验，错误定位到字段。

**FR-D-03 变体编辑（P0）**
- 以物种为主记录，形态作为变体；新增变体自动生成 id、挂到同组 `speciesId`，并更新 `variants`。
- 支持“设为主形态”“调整顺序”“删除变体（不能删最后一个）”。
- 修改变体名时同步 `formName`，不影响 `baseName`。

**FR-D-04 技能编辑（P0）**
- 表格：id、名称、属性、类别、威力、消耗、命中、目标、描述、tags。
- 支持按名称/属性筛选；新增时自动生成不冲突的 `skill-xxxx` id。
- 删除技能前检查是否被学习表引用；被引用时列出引用方，要求先处理。

**FR-D-05 学习表编辑（P0）**
- 以“精灵 × 技能”表格编辑：方法（精灵技能/血脉技能/技能石）、等级。
- 支持按精灵/技能双向查看；支持批量添加、删除、改方法/等级。
- 不允许重复 `(spirit, skill)`；等级 0–100，方法白名单。

**FR-D-06 数据校验（P0）**
- 包级：schema、gamePatch、source、spirits/skills 非空、id 唯一、引用完整。
- 记录级：必填、范围、类型、变体组一致、进化链不悬空。
- 校验结果分“错误/警告”：错误阻止应用；警告可继续但需确认（如缺图标、缺描述）。

**FR-D-07 导入/导出与差异（P1）**
- 导入 `compendium@1` JSON（替换/合并两种模式，合并需预览冲突）。
- 导出当前数据包到指定目录；导出前校验。
- 应用前显示 diff：新增/删除/修改的精灵、技能、学习表数量。

**FR-D-08 未知字段保留（P0）**
- 读取时保留 schema 中未识别的字段/扩展键，写回不丢失；避免未来字段被编辑器吞掉。
- 未知字段在 UI 中以“扩展字段（只读）”展示。

### 5.4 精灵图片替换

**FR-I-01 图片库（P0）**
- 网格展示 621 张图标；标记：缺失、小于 256、非 PNG、无透明通道、文件过大。
- 支持按物种/形态筛选、只看问题项；显示当前尺寸与文件大小。

**FR-I-02 替换与裁剪（P0）**
- 拖入 PNG/JPG；自动按最长边缩放到 256，居中放在透明方形画布。
- 提供裁剪框（方形）、缩放、平移、去透明边（自动裁掉四周全透明像素）、恢复原图。
- 输出统一 256×256 PNG（带 alpha），覆盖 `data/icons/{spiritId}.png`。
- 原图可选保留到 `data/icons-source/{spiritId}.png`（P1）。

**FR-I-03 多尺寸预览（P0）**
- 同一图片并排预览 44（列表）、96（卡片）、190（详情）三个尺寸，检查发虚/裁切。
- 预览背景可切换白/深灰，检查透明边。

**FR-I-04 批量替换（P1）**
- 按文件名（`{spiritId}.png`、`NO.001.png`、中文名.png）批量匹配；匹配失败的列成清单，不静默跳过。
- 批量替换前显示“将覆盖 N 张”的确认与备份。

**FR-I-05 图片规范（P0）**
- 仅 PNG/JPG 输入；输出 PNG、sRGB、256×256、透明背景。
- 不做 AI 抠图；需要时由用户提供已去背的 PNG。

### 5.5 主题编辑（颜色/字体/间距/圆角）

**FR-T-01 Token 编辑（P0）**
- 分组：颜色、字体、间距、圆角、阴影/边框。
- 颜色 token 至少：页面背景、卡片背景、卡片边框、主文字、次文字、弱文字、主色、强调色（橙）、成功/警告/错误、列表选中、导航背景/选中。
- 字体 token：字体族（系统已安装）、标题/正文/辅助字号、行高。
- 间距/圆角：卡片内边距、区块间距、卡片圆角、chip 圆角。
- 每个 token 显示当前值、默认值、作用范围；支持单项重置与全部重置。

**FR-T-02 实时预览与对比（P0）**
- 改 token 后预览立即刷新；提供“默认/当前”并排或闪烁对比。
- 显示对比度警告（正文与背景对比度 < 4.5:1 时标黄），但不强制阻止。

**FR-T-03 主题导入/导出（P1）**
- 导出 `theme@1` 文件；导入时校验并预览，不直接应用。

### 5.6 布局编辑（区块级自由画布）

**FR-L-01 画布与卡片（P0）**
- 画布包含 `list`、`hero`、`abilities`、`evolution`、`variants`、`skills`、`source` 七张卡片；每张卡片有 id、位置、尺寸、z-order、锁定、显隐。
- 左侧结构树与画布双向选中；点树高亮卡片，点卡片展开对应检查器。
- 画布支持缩放视图（50%–150%）仅影响编辑视图，不写入配置。

**FR-L-02 拖拽、缩放与吸附（P0）**
- 鼠标拖拽移动，8 个控制点缩放；方向键 1px 微调，Shift+方向键 10px。
- 默认 8px 网格吸附；靠近其他卡片边缘/中心时显示对齐辅助线；Alt 临时关闭吸附。
- 允许重叠；重叠时显示橙色描边/警告，并支持置顶/置底。
- 所有操作进入撤销栈；拖拽结束才写一条历史，避免每像素一条。

**FR-L-03 检查器（P0）**
- 数值输入：X、Y、宽、高、z-order；越界自动夹紧。
- 最小尺寸：`list` 280×300；`hero` 320×240；其他卡片 200×80。
- 锁定/显隐开关；`hero` 不可删除、不可隐藏到完全不可见（至少保留标题占位）。
- 显示“实际渲染尺寸”（WPF 测量值），与输入值不一致时提示。

**FR-L-04 窄窗兜底与校验（P0）**
- 预览提供“1100 自由画布 / 980 流式兜底”两档；980 档只读展示回退效果。
- 应用前检查：卡片是否完全在画布外、是否小于最小尺寸、是否与列表卡完全重叠导致不可操作。
- 若 980 回退布局出现裁切，给出警告但不阻止（回退布局由内置默认保证可用）。

**FR-L-05 恢复默认（P0）**
- 一键恢复 `layout@1` 默认画布：按当前 1100 布局的实测坐标生成，列表 356 宽、hero 在右、各卡片纵向排列。
- 支持只重置选中卡片、只重置尺寸、全部重置三种粒度。

### 5.7 应用与发布

**FR-A-01 应用前校验（P0）**
- 数据 schema/引用、主题 token 范围、布局约束全部通过才允许应用。
- 显示将写入的文件清单与大小；检测目标目录是否可写。

**FR-A-02 备份与原子替换（P0）**
- 备份到 `{workspace}/.studio/backups/{timestamp}/`，保留最近 10 份。
- 先写 `.tmp`，再 `File.Replace`/原子移动；失败自动恢复备份。
- 应用后复读并再次校验；失败提示回滚入口。

**FR-A-03 运行中检测（P0）**
- 检测 `RocoRecorder` 进程；运行中提示关闭，不强制杀进程。
- 文件被占用时明确提示是哪个文件。

**FR-A-04 差异与回滚（P0）**
- 应用前显示 diff 摘要；应用后记录结果。
- 备份列表可查看时间、文件数、数据版本；一键回滚并再次校验。

**FR-A-05 不发布 exe（P0）**
- Studio 只写 `data/`、`ui/`、`icons/`；不复制/替换 exe，不触发 build/publish。
- 明确提示：“配置只对已支持 `theme@1/layout@1` 的主程序生效”。

### 5.8 撤销/重做与帮助

**FR-U-01 撤销/重做（P0）**
- 数据编辑、图片替换、主题/布局修改进入统一撤销栈，至少 50 步。
- 撤销跨模块时提示“将同时撤销图片与主题改动”。

**FR-U-02 快捷键（P1）**
- Ctrl+Z / Ctrl+Y / Ctrl+S / Ctrl+Enter（应用）/ F5（刷新预览）。

**FR-U-03 内置说明（P1）**
- 每个面板提供一句话说明与“为什么需要这个字段”；链接到本需求文档。

---

## 6. 数据与文件契约

### 6.1 目录

```text
workspace/
  RocoRecorder.exe            # 发布目录才有
  data/
    compendium.json           # compendium@1，编辑器读写
    icons/{spiritId}.png      # 256×256 PNG
    icons-source/             # 可选，保留原图
  ui/
    theme.json                # theme@1
    layout.json               # layout@1
  .studio/
    backups/{timestamp}/
    drafts/
    studio.log
```

### 6.2 `theme@1`（示例）

```json
{
  "schema": "theme@1",
  "colors": {
    "page": "#F2F2ED",
    "card": "#FFFFFF",
    "cardBorder": "#E7E7DE",
    "textPrimary": "#1F1F1F",
    "textSecondary": "#5F5F57",
    "textMuted": "#8A8A80",
    "accent": "#6FAF5F",
    "orange": "#E8893C",
    "navBackground": "#181818",
    "navSelected": "#2D3B2D",
    "listBackground": "#222222"
  },
  "typography": {
    "fontFamily": "Microsoft YaHei UI",
    "titleSize": 30,
    "sectionSize": 15,
    "bodySize": 12.5,
    "captionSize": 10.5
  },
  "spacing": { "cardPadding": 20, "sectionGap": 16 },
  "radii": { "card": 12, "chip": 10, "button": 18 }
}
```

### 6.3 `layout@1`（示例）

```json
{
  "schema": "layout@1",
  "compendium": {
    "canvas": { "width": 878, "height": 688 },
    "flowBreakpoint": 854,
    "items": [
      { "id": "list", "x": 0, "y": 0, "w": 356, "h": 688, "z": 0, "visible": true, "locked": true },
      { "id": "hero", "x": 370, "y": 0, "w": 508, "h": 470, "z": 1, "visible": true, "locked": false },
      { "id": "abilities", "x": 370, "y": 482, "w": 508, "h": 110, "z": 1, "visible": true, "locked": false },
      { "id": "evolution", "x": 370, "y": 604, "w": 508, "h": 130, "z": 1, "visible": true, "locked": false },
      { "id": "variants", "x": 370, "y": 746, "w": 508, "h": 110, "z": 1, "visible": true, "locked": false },
      { "id": "skills", "x": 370, "y": 868, "w": 508, "h": 420, "z": 1, "visible": true, "locked": false },
      { "id": "source", "x": 370, "y": 1300, "w": 508, "h": 40, "z": 1, "visible": true, "locked": false }
    ],
    "flowOrder": ["hero", "abilities", "evolution", "variants", "skills", "source"]
  }
}
```

说明：

- `canvas` 为图鉴内容区设计尺寸，E1 实测当前 1100×760 主窗口后写入；示例坐标仅示意，最终由实测生成。
- `items` 中坐标/尺寸均为像素，原点在内容区左上角；`z` 越大越靠上。
- 宽于 `flowBreakpoint`（即内容宽度足够）走自由画布；窄于阈值走内置流式布局，忽略 `items` 坐标，只参考 `flowOrder` 与默认尺寸。
- 列表卡默认锁定，避免误拖后找不到列表；hero 卡不可删除。
- `height` 可大于视口；页面整体滚动，不要求所有卡片塞进 688。


### 6.4 `compendium@1`

不改变现有 schema 与字段；编辑器只做增删改与校验。用户手工修改后：

- `gamePatch` 改为 `custom-{yyyyMMdd}`；
- 保留原 `source.site` / `snapshotDate`，另加 `source.editor = "RocoRecorder Studio"`（P1，需确认是否允许扩展字段）；
- 写回时保留未知字段（FR-D-08）。

### 6.5 原子写入

所有正式写入走：`写 .tmp` → 校验 `.tmp` → 备份目标 → `File.Replace` → 复读校验。任何一步失败都保留旧文件。

---

## 7. 界面信息架构

```text
┌──────────────────────────────────────────────────────────────────────┐
│ 工作区: ...\publish   [数据] [图片] [主题] [布局]   预览: 1100×760 ▼  │
│                                              [刷新] [应用] [回滚]     │
├───────────────┬──────────────────────────────────┬───────────────────┤
│ 左：结构树     │ 中：真实控件预览                  │ 右：属性/表单      │
│  · 图鉴        │  ┌────────────────────────────┐  │  颜色 token       │
│    · 列表      │  │ 深色列表 │ 浅色详情卡片    │  │  字号/间距        │
│    · hero      │  │          │ 大立绘 + 雷达   │  │  区块顺序         │
│    · 特性      │  │          │ 技能表          │  │  数据字段         │
│    · 进化      │  └────────────────────────────┘  │  图片裁剪         │
│    · 技能      │                                  │                   │
├───────────────┴──────────────────────────────────┴───────────────────┤
│ 校验: 0 错误 2 警告 | 日志: ...                  [查看 diff] [备份]   │
└──────────────────────────────────────────────────────────────────────┘
```

模式切换只改变右侧检查器与中间预览的编辑能力，不重建工作区：

- **数据**：左树 = 物种/形态/技能；右 = 表单/表格；中 = 图鉴详情预览。
- **图片**：左 = 图片库；中 = 裁剪 + 三尺寸预览；右 = 替换/批量。
- **主题**：左 = token 分组；中 = 预览；右 = 颜色/字体/间距。
- **布局**：左 = 卡片树；中 = 自由画布预览；右 = 坐标/尺寸/z-order/显隐。

---

## 8. 非功能需求

| 项 | 要求 |
|---|---|
| 平台 | Windows 10 19041+，x64，.NET 8 WPF |
| 启动 | 打开 621 精灵/579 技能/30k 学习表工作区 ≤ 3 s |
| 预览 | token/布局改动到预览刷新 ≤ 100 ms；数据保存后刷新 ≤ 300 ms |
| 图片 | 单张 256 PNG 处理 ≤ 1 s；621 张批量 ≤ 60 s（可取消、有进度） |
| 保存 | 数据包保存 ≤ 1 s；应用（含校验/备份）≤ 5 s |
| 可靠性 | 不产生损坏 JSON；任何失败可回滚；断电/崩溃后草稿可恢复 |
| 依赖 | 不引入需要联网的运行时；图像处理只用 WPF/WIC，不依赖 Python |
| 安全 | 只访问用户选择的工作区；不写系统目录；不执行工作区里的脚本 |
| 可维护 | 配置 schema 版本化；默认值与主程序同源；新增 token 不需要改编辑器核心 |
| 可访问性 | 中文界面；键盘可达；校验错误可读 |

---

## 9. 设计推进顺序（按此逐步开工）

> 原则：每个阶段独立可验收、可停；不一次性开工。先做“不会破坏现有程序”的底层，再做“会写文件”的功能，最后做“发布”这种不可逆操作。

### E0 需求与契约（本阶段）

- 交付：本文件 v0.2；确认第 0.1 节已确认决策；冻结 `theme@1` / `layout@1` 第一版字段。
- 验收：用户确认范围与顺序；无代码改动。

### E1 应用侧配置化（前置，必须先做）

- 目标：主程序支持 `ui/theme.json`、`ui/layout.json`；默认视觉与当前一致；宽屏走区块级自由画布，980 宽回退流式布局；坏配置回退。
- 工作：
  - 新增共享的 `ThemeTokens` / `CompendiumLayout` 模型与 `ThemeStore` / `LayoutStore`；
  - 把图鉴页/列表/外壳中硬编码的颜色、字号、间距、圆角替换为 `DynamicResource`（先覆盖本次要编辑的 token，不求一次全量）；
  - 把图鉴详情拆成 `HeroSection`、`AbilitiesSection`、`EvolutionSection`、`VariantsSection`、`SkillsSection`、`SourceSection` 六个独立控件；列表包装为 `ListSection`；
  - 新增 `CompendiumCanvas`：按 `layout.json` 的 `items` 用 `Canvas` 定位/设置宽高/z-order；卡片内部仍用现有自适应布局；
  - 生成默认 `layout.json`：以当前 1100×760 的实测坐标为基准（列表 356 宽、hero 在右、各卡片纵向排列），确保首次启动像素级接近当前版本；
  - 980 流式兜底：内容宽度小于 `flowBreakpoint` 时，切回现有列表+详情流式布局，忽略坐标，只保留顺序/显隐；
  - 缺文件/字段/非法值 → 使用内置默认值，日志记录一次；
  - 新增 `--themetest` / `--layouttest` 自检（只验证配置加载、画布坐标与窄窗兜底，不跑录制）。
- 交付：默认视觉不变；改 `theme.json` 的 `orange` 能改变按钮色；改 `layout.json` 的 `skills.x/y` 能移动技能卡；980 宽自动回退且不裁切。
- 验收：`--themetest`、`--layouttest` 通过；1100 截图像素级接近当前版本；980 截图与当前流式布局一致；非法配置不崩溃。
- 风险：这是本次最大的结构性改造（拆 section + Canvas 宿主），必须先做、单独提交；XAML 硬编码分批替换；不碰录制页。


### E2 Studio 骨架与预览

- 目标：Studio 能打开工作区、显示真实图鉴预览，只读。
- 工作：新建项目/解决方案引用；工作区选择与兼容性检查；模式切换；宿主 `CompendiumView`；1100/980 两档；日志与底部状态栏。
- 交付：打开 `artifacts/t12/publish`，左树显示 466 物种，中间预览与主程序一致；不写任何文件。
- 验收：冷启动 ≤3 s；切换 1100/980 不裁切；无异常退出。

### E3 数据录入

- 目标：精灵/变体/技能/学习表的表单与表格编辑，保存到草稿，校验后应用。
- 工作：数据树、表单、技能表、学习表、校验器、撤销栈、JSON 读写（保留未知字段）、diff 摘要。
- 交付：改迪莫描述/新增一个变体/改一条学习表 → 应用 → 主程序显示；错误数据被阻止。
- 验收：校验覆盖 FR-D-06；保存后 `compendium.json` 可被主程序加载；撤销 10 步正常。

### E4 图片替换

- 目标：拖入、裁剪、256 输出、三尺寸预览、批量匹配。
- 工作：图片库、裁剪器（缩放/平移/去透明边）、PNG 编码、批量导入、备份。
- 交付：替换迪莫图标 → 列表 44/详情 190 均清晰；批量 621 张有进度与报告。
- 验收：输出全部 256×256 PNG；透明通道保留；失败清单可导出；应用后可回滚。

### E5 主题编辑

- 目标：颜色/字体/间距/圆角 token 可视化编辑，实时预览。
- 工作：token 检查器、颜色选择器、对比度提示、默认/重置、主题导入导出。
- 交付：改主色/卡片圆角/标题字号 → 预览即时变化 → 应用 → 主程序生效。
- 验收：token 全覆盖当前图鉴与外壳；非法值夹紧；默认主题与 E1 内置默认一致。

### E6 布局编辑

- 目标：整个图鉴页的区块级自由画布——拖拽、缩放、吸附、z-order、显隐、锁定；1100 自由画布与 980 流式兜底都可预览。
- 工作：画布宿主、七张卡片、选择框/控制点、对齐辅助线、8px 吸附、属性检查器、撤销、越界/重叠校验、恢复默认、两档预览切换。
- 交付：把技能卡拉到 hero 右侧、列表改 320 宽、隐藏来源 → 1100 应用后主程序生效；980 自动回退且列表/详情不裁切。
- 验收：拖拽/缩放/撤销稳定；重叠有警告；卡片不能拖出画布到完全不可见；应用后重启仍生效；回滚恢复旧布局。


### E7 发布、备份与回滚

- 目标：一键应用、备份、原子替换、diff、回滚、运行中检测。
- 工作：应用管线、备份管理、文件锁检测、复读校验、失败回滚、结果日志。
- 交付：应用后发布目录可直接启动；破坏配置的应用被阻止；回滚恢复上一版。
- 验收：模拟写入失败（只读文件）能自动回滚；备份保留 10 份；不复制 exe。

### E8 打磨与交付

- 目标：快捷键、帮助、错误提示、崩溃恢复、打包。
- 工作：Ctrl+Z/Y/S、F5、字段说明、空状态、异常日志、Studio 绿色包/单文件。
- 交付：维护者可按文档独立完成“改数据 + 换图 + 调布局 + 发布”。
- 验收：一次完整走查（S1–S6）无阻塞；文档含 10 分钟上手。

### 顺序理由（为什么不是先做布局编辑器）

1. 没有 E1 的运行时配置，布局编辑器只能改 XAML/重编译，违背“实时预览”的目标。
2. E2 的预览宿主是 E3–E6 的共同基础设施，先打通它，后面每阶段都能立刻看到效果。
3. E3/E4 风险低、收益直接，可以先替换掉“手改 JSON/手工压图”的高频痛点。
4. E7 会写正式目录，必须等数据/主题/布局的校验都稳定后再做。

---

## 10. 风险与应对

| 风险 | 影响 | 应对 |
|---|---|---|
| 硬编码样式太多，E1 工作量大 | 拖慢整个计划 | 只抽本次要编辑的 token；按图鉴→外壳→录制页分批；每批截图对比 |
| 运行时配置导致布局碎裂 | 用户看到错位 | 区块级白名单 + 最小尺寸 + 8px 吸附 + 980 流式兜底；坏配置回退默认 |
| 自由画布在窄窗失效 | 用户觉得“排了没用” | 编辑器明确标注 980 只读兜底；E1 同时验证两条路径；后续可做双画布 |
| 编辑器写坏数据 | 图鉴打不开 | 工作副本 + 校验 + 备份 + 原子替换 + 复读校验 |
| 官方数据更新覆盖手工修改 | 录入丢失 | v1 明确“编辑即复制”，应用前备份；v2 做 base+overlay 合并 |
| 图片处理质量差 | 立绘发虚/锯齿 | 统一 256 PNG；三尺寸预览；保留原图；不放大低分辨率源图 |
| Studio 与主程序 schema 漂移 | 配置不生效 | schema 版本 + 兼容性检查 + 默认值同源 |
| 文件被运行中的程序占用 | 应用失败 | 运行中检测 + 明确提示 + 失败回滚 |

---

## 11. 后续待定（不阻塞 E1）

Q1–Q7 已在 0.1 节确认，以下是实现中可再定的细节：

| 编号 | 问题 | 当前建议 |
|---|---|---|
| Q8 | 画布是否允许卡片重叠？ | 允许，重叠给警告并显示 z-order；不阻止 |
| Q9 | 吸附步长与对齐线？ | 默认 8px 网格 + 边缘/中心对齐；Alt 临时关闭 |
| Q10 | 是否保留原始图片？ | P1 保留到 `data/icons-source/`，便于重新裁剪 |
| Q11 | 官方数据更新后的合并？ | v1 编辑副本 + 备份；v2 评估 base+overlay |
| Q12 | 是否导出 XAML 快照？ | v2 可选；v1 不做，避免双轨 |
| Q13 | 980 阈值精确值？ | E1 实测内容区后写入 `flowBreakpoint`，不手写死 |

---

## 12. 附录：当前基线（供布局编辑器默认值参考）

- 主窗口：1100×760，最小 980×620；左导航 190。
- 图鉴内容区：1100 宽时约 846×688（自由画布设计尺寸）；980 宽（客户区约 966）时约 744×548（流式兜底）。
- 图鉴列表：宽 356，行高 52，列表图标 44。
- 详情：浅色页面（当前约 `#F2F2EC`），白色卡片，卡片圆角 12（hero 卡 14），内边距 20。
- hero：立绘 190，雷达 400×290（按可用宽度拉伸，MaxWidth 440），总种族值独立行。
- 默认排布：列表在左（356 宽），hero 在右，特性/进化/变体/技能/来源依次向下；E1 以实测坐标写入 `layout.json`。
- 字体：Microsoft YaHei UI；标题 30，区块标题 15，正文 12.5，辅助 10.5。
- 数据：621 形态 / 466 物种 / 579 技能 / 30,739 学习关系；图标 256×256 PNG。

---

## 13. E1 实施进展（2026-12-05）

E1 的应用侧前置已完成首版，Studio 本体尚未开始（E2）。

### 13.1 已实现

- `theme@1`：`ThemeConfig` + `ThemeStore.Load()`；颜色/圆角/间距/字号；`ui/theme.json` 随构建/发布复制。图鉴与外壳均通过 `DynamicResource Theme.*` 读取，缺失/损坏回退默认。
- `layout@1`：`CompendiumLayout` + `LayoutStore.Load()`；`canvas`（设计尺寸 846×688）、`flowBreakpoint`（默认 840）、`items`（id/x/y/w/h/z/visible/locked）、`flowOrder`、`gap`、`flowListWidth`。
- `CompendiumCanvas`：宽屏按坐标自由摆放，窄屏自动回退“列表 + 纵向卡片”；列表宽随窄屏收缩；隐藏卡片不占位。
- `CompendiumView`：拆成 7 张独立卡片（list/hero/abilities/evolution/variants/skills/source），全部放进 `CompendiumCanvas`；数据/详情逻辑不变。
- 自检：`--themetest` / `--layouttest`；`--uinshot ... width:980 height:640` 可截窄屏。

### 13.2 默认布局

`ui/layout.json`（设计坐标，内容区 846×688）：列表 0,0,356×660；hero 372,0,474×660；特性 372,672,474×140；进化 372,824,474×160；变体 372,996,474×136；技能 372,1144,474×430；来源 372,1586,474×28。1100 窗口下 7 张卡全部在画布内；980 窗口下切 flow。

### 13.3 验证结果（Debug）

- `--themetest` / `--layouttest` ok=true：1100 = canvas、7 卡；980 = flow、7 卡、列表宽 333.96；accent 默认 `#6FAF5F`，内存覆盖为 `#FF0000` 后读取一致。
- `--compendiumtest` ok=true：466 物种/10 行虚拟化/103ms；迪莫 53 技能/5 形态；圣光迪莫、火神跳转正常。
- 截图：`artifacts/t12/e1-canvas2.png`（1100）、`e1-flow980b.png`（980）、`e1-flow980-skills.png`（980 技能表）；1100 与改版前视觉一致，980 技能表 8 列可读。
- 按用户要求，E1 不跑录制回归。

### 13.4 限制（留给 E6）

- 画布坐标是设计尺寸，不是任意窗口的绝对像素；窗口变宽时画布不自动缩放，变窄到阈值以下整体切 flow。
- 尚无拖拽/缩放/吸附/对齐线，也没有 Studio 预览；这些属于 E2/E6。
- 卡片内容仍按自身宽度自适应；`theme@1` 的 radii/spacing/fonts 已读取但只有颜色真正接入 XAML，圆角/间距/字号 token 在 E5 接入。
- flow 下卡片数量计入“列表 + 详情卡”；画布下为 7 张。

---

## 14. E2 实施进展（2026-12-05）

E2 交付“独立 Studio 骨架 + 只读预览”，已能打开工作区、显示 466 物种树、以真实 `CompendiumView` 预览 1100/980 两档布局。

### 14.1 已实现

- 新项目 `src/RocoRecorder.Studio`（WinExe，x64，引用 `Data` 与 `Compendium`，不引用 App/Recorder）；已加入 `RocoRecorder.sln`。
- `StudioWorkspace`：自动从 exe 目录向上查找 `RocoRecorder.sln`，默认打开 `artifacts/t12/publish`；也支持 `--workspace <dir>`；读取 `data/compendium.json`、`ui/theme.json`、`ui/layout.json`；只读。
- 三栏工作台（1720×940）：左侧工作区结构树（虚拟化，根“精灵图鉴（466 物种）”，子项 466）；中间预览（mock 190px 导航 + 真实 `CompendiumView`，1100×760 / 980×620 两档）；右侧工作区信息、预览状态、选中精灵、日志；底部状态栏与“只读模式”提示。
- 预览尺寸切换同步下拉框；树选中与图鉴列表/详情选中联动（`SelectSpirit`）。
- `CompendiumView` 增加 `LoadSnapshot(snapshot)`，Studio 直接注入工作区快照，不读取自身 exe 的 data。
- 自检：`--studiotest <json>` 校验物种数、1100 canvas/7 卡、980 flow/7 卡、默认选中与数据版本；`--studioshot <png> [980]` 渲染整窗截图。

### 14.2 验证结果（Debug）

- `--studiotest` ok=true：workspace=`artifacts/t12/publish`，species=466，mode1100=`canvas`，cards1100=7，selected=迪莫，mode980=`flow`，cards980=7，dataVersion=`official-2026-12-05（compendium@1）`，wroteFiles=false。
- 构建：0 警告 0 错误。
- 截图：`artifacts/t12/studio-1100.png`、`studio-980.png`；三栏、树、预览、属性、日志均正常，两档预览无裁切。
- 按用户要求，不跑 `--uitest/--rectest`。

### 14.3 限制（留给后续）

- 只读：还不能编辑数据/图片/主题/布局，E3–E6 接入。
- 预览中的左侧导航是 190px mock，不启动真实 ShellWindow；录制页不在 E2 范围。
- 树只按物种平铺，没有搜索/筛选（E3）。
- 预览不能拖动卡片；画布编辑在 E6。

---

## 15. E3 实施进展（2026-12-05）

E3 交付“数据录入”：Studio 从只读预览升级为**草稿编辑**，支持精灵、技能、学习表三类数据，带校验、撤销、草稿副本与应用到发布（自动备份）。

### 15.1 已实现

- `DraftPackage`：保留原始 `JsonObject`，只改已知字段，**未知字段/未来字段写回时保留**；包装 `Spirits/Skills/Learnsets`；提供 `AddVariant/RemoveSpirit/AddSkill/RemoveSkill/ReplaceLearnsets/Validate/SaveDraft/ToJson`。
- `SpiritEditorWindow`：编号、名称、英文名、基础名、形态名、物种 id、属性（1–2）、别名、六维、进化 from/to、描述、图标只读。
- `SkillLibraryWindow`：搜索、表单编辑、新增/删除；删除前检查学习表引用。
- `LearnsetEditorWindow`：DataGrid 编辑技能/方式/等级，支持添加、删除、打开技能库；保存时校验引用、方式白名单、等级 0–100、同技能不重复。
- Studio 工具栏：选择工作区、重新加载、**撤销**、**保存草稿副本**、**应用到发布（自动备份）**、**校验**；左侧树增加 id/编号/名称过滤；右侧新增“编辑草稿”“校验”卡片；底部显示草稿状态。
- 撤销：每次保存对话框前把整包 JSON 压栈（最多 40 步），撤销后重建草稿与预览。
- 应用到发布：先 `Validate()` 拦截错误，确认后写 `data/compendium.json.bak-yyyyMMdd-HHmmss`，再以临时文件原子替换；不触碰图标与其他文件。
- 自检：`--studiotest` 增加 `draftSpirits=621` 与“改名字→刷新→撤销”三态断言；`--studiodialogtest` 依次打开三个编辑窗；`--studioapplytest` 在副本上验证备份+原子替换。

### 15.2 验证结果（Debug）

- 构建：0 警告 0 错误。
- `--studiotest` ok=true：species=466、draftSpirits=621、`draftEdit=before=迪莫;edited=迪莫·测试;undo=迪莫`、1100 canvas/7 卡、980 flow/7 卡、wroteFiles=false。
- `--studiodialogtest` ok=true：`spiritEditor/learnsetEditor/skillLibrary` 均 opened。
- `--studioapplytest` ok=true：在 `artifacts/t12/applytest-*/` 副本上改名→应用，`backupExists=true`、`tempGone=true`、`sourceUntouched=true`、重新加载读回“迪莫·应用测试”。
- 应用前/后工作区 `data/compendium.json` 的 LastWriteTime 未变化（自检不写工作区）。
- 截图：`artifacts/t12/studio-e3.png`。
- 按用户要求，不跑 `--uitest/--rectest`。

### 15.3 限制（留给 E4–E7）

- 图片仍是只读路径；替换/裁剪/批量导入在 E4。
- 主题/布局仍是只读预览；编辑在 E5/E6。
- 数据编辑直接作用于单份 `compendium.json`，没有“官方基线 + 用户覆盖层”的合并；官方数据更新时需重新导入（已知限制）。
- 没有批量编辑（按属性筛选后统一赋值、CSV 导入）与数据 diff 视图。
- 应用到发布不检测主程序是否正在运行；写入前仅做 JSON 合法性校验与备份。

---

## 16. E4 实施进展（2026-12-05）

E4 交付“图片替换”：把 `data/icons` 从只读资源变成可浏览、替换、批量导入、备份与恢复的图片库。仍不涉及主题和布局。

### 16.1 已实现

- `StudioImageLibrary`：扫描 621 个形态图标，显示名称/编号/形态/尺寸/体积/相对路径，标记缺失与低清（非 256 或非正方形）；`IconDirectory=data/icons`，备份到 `data/icons-backup/{yyyyMMdd-HHmmss}/`。
- `ImageLibraryWindow`：左侧 440 宽列表 + 搜索/状态筛选（全部/缺失/低清）；右侧 190/96/44 三尺寸预览；按钮“替换图片…/恢复此图/批量导入…/恢复全部/导出失败清单”。
- `ImageCropWindow`：256 视口、拖动平移、1–4 倍缩放、滚轮缩放、适合画面、去透明边；输出 256×256 PNG（保留 alpha，`Pbgra32`）。
- 替换流程：读原图 → 居中裁方 → 缩放 256 → 旧图先备份 → 写 `data/icons/{n}.png` → 必要时回写 `Spirit.Assets.Icon`（`DraftSpirit.SetIcon`）→ 清空 `IconPathConverter` 缓存 → 刷新预览。
- 批量导入：按文件名匹配 `spirit-1`、`1.png`、`NO.001.png`、`迪莫.png`；未匹配/重复/损坏进入失败清单，可导出为文本。
- 自检：`--studioimagetest` 用合成 2×2 透明边图验证“替换 256 / 角 alpha=0 / 中心 alpha=255 / 备份 / 恢复 / 批量 1 成功 / 失败清单”；`--studioimageshot` 离屏截图。

### 16.2 验证结果（Debug）

- 构建：0 警告 0 错误。
- `--studioimagetest` ok=true：`replaced=256×256`、`cornerAlpha=0`、`centerAlpha=255`、`backupExists=true`、`restored=2×2`、`batchSucceeded=1`、`batchFailures=0`、`publishEntries=621`、`publishMissing=0`、`publishLowRes=0`。
- `--studioimageshot`：`artifacts/t12/studio-images.png`，三尺寸预览与 621 条列表正常。
- 按用户要求，不跑 `--uitest/--rectest`。

### 16.3 限制（留给 E7）

- 图片替换**直接写工作区**（每次先备份），不进入草稿包；“保存草稿副本/应用到发布”不改变图片。撤销用“恢复此图/恢复全部”，不参与草稿的 Ctrl+Z 历史。
- 备份按时间戳目录累积，暂未做自动清理/保留策略。
- 批量匹配只认文件名，不做模糊名称匹配；不支持多选批量替换。
- 裁剪器只有平移/缩放/去透明边，没有旋转、翻转、橡皮擦或背景移除。
- 输出固定 256×256 PNG；不保留原始大图（如需再裁切需重新选择源文件）。

---

## 17. E5 实施进展（2026-12-05）

E5 交付“主题编辑”，并顺带补上“从零新增/导入精灵”。新增精灵属于数据录入的延伸，先于主题落地。

### 17.1 新增/导入精灵

- `NewSpiritWindow`：名称、编号、主/副属性（18 种 + 无）、六维、描述、可选图标；保存后生成 `spirit-{N}`，`speciesId` 指向自身，`order` 接在现有最大值之后。
- `DraftPackage.AddSpirit(...)` 只改内存草稿；点“保存草稿副本/应用到发布”才落盘。
- 图标：选择文件后居中裁方、缩放 256×256 PNG，写入 `data/icons/{spirit.Id}.png`，并回写 `assets.icon`；不覆盖已有文件。
- 新增后自动选中并刷新左侧树/预览；可继续用“编辑精灵/添加形态/技能池”补进化、特性、学习表。
- 自检 `--studionewspirittest`：复制工作区数据到临时目录，新增“测试精灵”，断言 621→622、id=`spirit-622`、图标 256×256、原工作区 JSON 哈希不变。

### 17.2 主题 token

- `ThemeConfig.Clone()`、`ThemeStore.Save(path, config)`：保存前备份旧文件，临时文件原子替换。
- `CompendiumTheme.Apply` 现在真正写入：
  - 颜色 26 个（`Theme.cardBackground`、`Theme.sectionTitle`……）；
  - 圆角 3 个（`Theme.Radius.card/chip/hero`，`CornerRadius`）；
  - 间距 2 个（`Theme.Space.sectionGap/cardGap`）；
  - 内边距 `Theme.Thickness.cardPadding`；
  - 字号 3 个（`Theme.Font.sectionTitle/heroName/body`）。
- 数值夹紧：圆角 0–48、间距 0–48、字号 6–64；非法颜色不写入，预览保持上一次有效主题。
- `CompendiumView` 中卡片圆角/内边距、区块标题字号、chip 圆角、hero 圆角、精灵名字号、描述字号改为 `DynamicResource`，与 token 联动。
- `ThemeEditorWindow`：左 token 列表（26 色 + 3 圆角 + 2 间距 + 3 字号），右值编辑 + 色块 + 说明；颜色支持 `#RRGGBB` / `#AARRGGBB` / 颜色名；实时回调预览；支持恢复默认、导入、导出、保存到 `ui/theme.json`。
- 保存后主程序需重启才读取新主题；Studio 预览立即生效。

### 17.3 验证结果（Debug）

- 构建：0 警告 0 错误。
- `--studiotest`：466 物种/621 形态、编辑撤销、1100 canvas/980 flow、7 卡、`wroteFiles=false`。
- `--studionewspirittest`：`before=621`、`after=622`、`newId=spirit-622`、`icon=256×256`、`workspaceJsonUnchanged=true`。
- `--studiotheme`：`cardRadius=20`、`heroFont=40`、`accent=#FF0000`，保存后重新读取一致。
- `--studioimagetest`：621/0/0，替换/恢复/批量全通过。
- 截图：`artifacts/t12/studio-e5.png`（Studio E5 工具栏）、`artifacts/t12/studio-theme.png`（主题编辑器）。
- 按用户要求，不跑 `--uitest/--rectest`。

### 17.4 限制（留给 E6–E7）

- 新增精灵只创建基础数据，不自动建立进化链/变体/学习表；需要后续手动补。
- 图标文件名为 `spirit-{N}.png`，与官方 `icons/{n}.png` 命名不同；批量导入仍按名称匹配，新增精灵不会被官方批量包覆盖。
- 主题编辑覆盖当前图鉴与外壳 token，但没有字体族、行高、阴影、边框粗细；布局坐标/顺序仍属 E6。
- 主题保存直接写工作区 `ui/theme.json`（带备份），不进入草稿包，不参与 `Ctrl+Z`；用“恢复默认/重新导入”回退。
- 没有主题对比度检查、token 搜索、只显示已修改项。

---

## 18. E6 实施进展（2026-12-05）

E6 交付“区块级自由画布”的可视化编辑：左侧列出七张卡片，中间是真实 `CompendiumView` 预览，右侧改数值；保存后写工作区 `ui/layout.json`。

### 18.1 编辑能力

- 七张卡片：`list`、`hero`、`abilities`、`evolution`、`variants`、`skills`、`source`。
- 点选卡片后可直接拖拽；8 个手柄缩放；8px 网格吸附（可关闭，按住 Alt 临时关闭）；方向键 1px、Shift+方向键 10px 微调。
- 卡片不能小于最小尺寸（`list` 280×300，`hero` 320×240，其余 200×80）；不能拖出画布；`list/hero` 不允许删除。
- 顶部显示与其它卡片的左/中/右、上/中/下对齐辅助线；重叠时检查器提示“与某卡片重叠”，只警告不阻止。
- 检查器可改 `X/Y/W/H/Z`、锁定、显示/隐藏、置顶/置底；显示“实际渲染”尺寸。
- 撤销栈 50 步（整份布局 JSON 快照）；“重置选中/重置全部”回到 `LayoutStore` 默认。
- 980 模式只读，按 `flowOrder` 流式排列，不能拖拽；切回 1100 恢复画布。
- 保存前 `Normalize` 夹紧，旧文件备份为 `layout.backup-yyyyMMdd-HHmmss.json`，临时文件原子替换。

### 18.2 文件与接口

- `CompendiumCanvas.Editing.cs`：`IsEditing`、`SnapEnabled`、`SelectedId`，拖拽/缩放/吸附/辅助线/键盘/渲染手柄与选中框。
- `CompendiumView` 新增：`LayoutEdited`、`LayoutEditStarted`、`LayoutSelectionChanged` 事件；`SetLayoutEditing`、`SelectLayoutCard`、`LoadLayout`、`GetLayoutSlot`、`CurrentLayout`、`LayoutCardIds`。
- `LayoutStore.Save(path, layout)`：备份 + 原子写 + camelCase。
- `LayoutEditorWindow`：1500×920；左卡片树、中 910×760 预览、右检查器；模式 1100/980、吸附、缩放、撤销、重置、保存。
- Studio 右侧新增“布局编辑…”按钮；保存后自动重载 `ui/layout.json`。

### 18.3 验证结果（Debug）

- 构建：0 警告 0 错误（Data/Recorder/Compendium/App/Studio）。
- `--studiolayouttest`：`moved=400,8,480,640,z1`；越界/过小夹紧为 `0,8,320,240,z1`；撤销回 `400,8,480,640,z1`；980=`flow`、1100=`canvas`；保存后读回一致；`undoDepth=1`。
- `--compendiumtest`：466 物种、10 行虚拟化、加载约 100ms。
- `--studiotest`：466/621、7 卡、编辑撤销、不写文件。
- `--studioimagetest`：621/0/0；`--studionewspirittest`：621→622；`--studiotheme`：圆角/字号/强调色保存读回一致。
- 截图：`artifacts/t12/studio-layout.png`（布局编辑器）、`artifacts/t12/studio-e6.png`（Studio 工具栏）。
- 按用户要求，仍不跑 `--uitest/--rectest`。

### 18.4 已知限制

- 只支持区块级自由画布，不支持卡片内部逐控件排版。
- 980 流式为只读兜底，不能在 UI 中调整 `flowOrder`（仍可手改 JSON）。
- 没有多选、成组、对齐吸附到画布边距之外的自定义参考线、旋转。
- 重叠只警告，不自动避让；Z 序需手动调。
- 撤销只覆盖当前编辑器会话，关闭窗口后不保留。
- 保存直接写 `ui/layout.json`，不进入数据草稿包，不参与“应用到发布”的备份流程（有自身备份）。

## 19. 两页导航与筛选（2026-12-05）

图鉴从“左列表 + 右详情”改为主窗口内的两级页面：初始只显示物种列表，点击某一宠物后才进入整宽详情；返回按钮回到列表。布局编辑器同步支持“列表页 / 详情页”两套画布。

### 19.1 页面结构

- 列表页：整宽 `846×688` 卡片 `list`，含搜索（名称/编号）、属性筛选（全部 + 18 属性）、计数、提示文字和虚拟化 `ListBox`。
- 详情页：六张整宽卡片 `hero`（846×700）、`abilities`、`evolution`、`variants`、`skills`、`source`，右上返回按钮；默认进入列表页。
- `layout@1` 扩展：`listCanvas`、`listItems`、`startPage`、`listFlowOrder`；详情卡默认 `X=0`、`W=846`，画布高度 1668。
- 兼容旧单页布局：`Normalize` 检测 `hero.X=372` 的旧结构，迁移为独立列表页并把详情卡拉通到整宽。

### 19.2 导航与筛选

- 列表选中 → `ShowPage("detail")` → `ShowDetail`；详情“← 返回图鉴” → `ShowPage("list")`，保留筛选条件。
- `SelectSpirit`/进化跳转/形态切换都先确保在详情页。
- 搜索即时过滤（`Contains`，不区分大小写），属性下拉按 `Types.Contains` 精确匹配；无结果显示“没有匹配的精灵”。
- 筛选只在列表页生效，不影响详情当前选中。

### 19.3 布局编辑器两页

- 顶部新增“页面”下拉；切换后左侧卡片树、画布、检查器、底部计数一起刷新。
- 列表页只有 `list` 一张卡，可拖拽/缩放；详情页六张卡；两页共用 `layout@1`，但坐标独立。
- `--studiolayouttest` 增加 `listPage/listRect/detailPage` 断言；`--studiolayoutshot` 支持 `detail:1`。

### 19.4 验证结果（Debug）

- 构建：0 警告 0 错误。
- `--compendiumtest`：466 物种、10 行虚拟化、初始页 `list`、火属性筛选 52、关键字“迪莫”筛选 1、列表首行选中后 `clickPage=detail`；选中后详情标题迪莫、53 技能/5 形态、圣光 53/5、进化火神。
- `--studiolayouttest`：`moved=400,8,480,700`、越界 `0,8,320,700`、撤销一致、`listPage=list`、`listRect=0,0,846,688,z0`、`detailPage=detail`、`undoDepth=1`。
- `--themetest/--layouttest`：1100 详情 6 卡、980 flow 6 卡。
- 截图：`artifacts/t12/two-page-list.png`、`two-page-detail.png`、`studio-layout-list.png`、`studio-layout-detail.png`。

### 19.5 已知限制

- 列表页与详情页共用同一套主题 token；列表页暂不支持独立主题。
- 筛选只有名称/编号与单属性，不支持多属性、技能、特性组合筛选（留给后续）。
- 列表行仍是全宽单列，未做网格卡片或多列。
- 详情页 `hero` 最小高度强制 700（整宽内容），避免总种族值被裁切；旧布局文件会被自动抬高。

---

## 20. 卡内元素全局样式编辑（2026-12-05）

E7 解决“卡片内按钮/雷达/文字只能改 XAML”的问题：布局编辑器右栏增加“卡内元素样式（全局）”，把按钮、chip、进化卡、雷达、名称/编号/总种族值纳入 `theme@1` 的 `elements` 段。修改立即作用于所有实例，保存后写入工作区 `ui/theme.json`。

### 20.1 编辑能力

- 五类元素：按钮（上一个/下一个/返回）、chip（属性/形态）、进化卡、雷达图、名称/编号/总种族值。
- 每类可改颜色、圆角、内边距、字号；雷达还可改宽高、最大值、数值/标签字号、是否显示数值。
- 颜色输入支持 `#RGB`、`#RRGGBB`、`#AARRGGBB` 和颜色名；失焦或回车应用，非法值不写入，预览保持上一次有效值。
- 数值实时夹紧：雷达宽 280–560、高 220–380、最大值 80–300，圆角 0–32，字号 6–64。
- 预览使用真实 `CompendiumView`，不是模拟控件；切到 980 模式仍可看到效果（980 只读布局，但主题仍生效）。
- “保存元素样式到 theme.json”只写主题，不动布局与数据；保存前自动备份旧 `theme.json`。

### 20.2 token 分组

| 组 | 颜色 | 数值 | 标志 |
|---|---|---|---|
| 按钮 | 背景/悬停/文字 | 圆角、水平内边距、垂直内边距、字号 | — |
| chip | 背景/边框/文字/选中背景/选中文字 | 圆角、字号 | — |
| 进化卡 | 背景/边框 | 圆角、图标尺寸、字号 | — |
| 雷达 | 填充/描边/网格/轴线/标签/数值 | 宽、高、最大值、数值字号、标签字号 | 显示数值 |
| 名称/编号/总种族值 | 总种族值背景/文字 | 名称字号、编号字号、总种族值字号 | — |

所有 token 在 `CompendiumTheme.Apply` 中写成 `Theme.E.*`（Brush）、`Theme.EN.*`（double）、`Theme.EF.*`（bool）；按钮/chip/进化卡的 `CornerRadius` 由 `Theme.EN.*Radius` 派生为 `Theme.Radius.*`，避免把 double 直接绑到 `CornerRadius`。

### 20.3 文件与接口

- `src/RocoRecorder.Compendium/ThemeConfig.cs`：`ThemeConfig.Elements`、`ElementTheme`（Colors/Numbers/Flags）、`Defaults`、`Clone`、`Apply`、`ClampElement`。
- `src/RocoRecorder.Compendium/CompendiumView.xaml`：按钮/chip/进化卡/名称/编号/总种族值/雷达宽高全部改 `DynamicResource`。
- `src/RocoRecorder.Compendium/StatRadar.cs`：`OnRender` 从资源读取颜色/最大值/字号/显示数值；数值与标签分开定位，六轴不重叠。
- `src/RocoRecorder.Studio/LayoutEditorWindow.xaml(.cs)`：右栏 `ElementCombo` + `ElementPropsPanel`，动态生成颜色/数字/布尔行；`ElementColor/ElementNumber/ElementFlag` 即时预览，`SaveElementTheme` 落盘。
- 自检属性：`ElementButtonBackgroundForTest`、`ElementRadarWidthForTest`、`ElementShowValuesForTest`。

### 20.4 验证结果（Debug）

- 构建：0 警告 0 错误。
- `--studiotheme`：`buttonOk=true`、`radarOk=true`（雷达宽 500、隐藏数值）、`cardRadius=20`、`heroFont=40`、`accent=#FF0000`，`ok=true`。
- `--compendiumtest`：466 物种、初始列表页、火属性筛选 52、关键字“迪莫” 1、点击进详情；雷达标签/数值不重叠。
- 截图：`artifacts/t12/studio-layout-elements.png`（右栏元素面板）、`two-page-detail.png`（雷达修正后详情）。

### 20.5 已知限制

- 只支持“全局元素样式”，不支持为某一张卡或某个按钮单独设样式。
- 字体族/字重固定，只开放字号；雷达顶点颜色（六维色）仍固定。
- 元素编辑没有独立撤销栈；撤销只覆盖布局/数据编辑，主题修改需手动改回或重新加载。
- 主题保存与布局保存分开，不参与“应用到发布”的备份链（`theme.json` 自身有备份）。
- 列表页的搜索框/筛选下拉暂未纳入元素 token。

---

## 21. 拖动遮挡修复、直接操作与取色器（2026-12-05）

### 21.1 问题与根因

用户反馈“详情页中修改雷达的位置，卡片会消失”。实际是在布局编辑器里拖动“详情头部”卡片：hero 的 z-order 是 1，下方特性/进化/形态/技能卡是 2–6，hero 被拖到它们上方时被白色卡片完全盖住，看起来像消失。

修复：编辑态下选中的卡片临时使用 `Panel.ZIndex=1000`，并在 `Select` 时同时触发 `InvalidateMeasure/Arrange/Visual`；取消选中后恢复原 `z`。这样拖动、缩放、键盘微调时选中的卡片始终在最上层。

### 21.2 直接移动/缩放

- 布局编辑器详情页预览中，点选卡片后可直接拖动；拖动 8 个角/边手柄缩放；方向键 1px、Shift+方向键 10px 微调。
- 选中卡片自动置顶，避免再次被下方卡片遮挡；重叠时右栏仍显示“与某某重叠”提示。
- 顶部提示改为“点选卡片拖动、拖角缩放；选中卡片自动置顶，右侧改数值”。
- 自检 `--studiolayoutshot ... detail:1 move:1` 把 hero 移到 `(96,260)`，截图确认完整显示在特性卡之上。

> 本轮“直接操作”的对象是卡片（hero、特性、进化、形态、技能、来源）。卡内按钮/chip/雷达/文字随卡片移动，尺寸与颜色仍在右栏“卡内元素样式（全局）”中调整；尚未实现把单个按钮从卡片布局中拖出。

### 21.3 简易取色器

- 颜色行右侧色块可点击，打开 `ColorPickerWindow`：
  - 36 个预设色块（中性色、橙/绿/蓝/紫/红系）；
  - RGB 三条 0–255 滑杆；
  - HSV 三条滑杆（H 0–360、S/V 0–100）；
  - 预览块 + `#RRGGBB` 输入，回车/失焦生效；
  - 取消/确定；确定后回写 token 并立即预览。
- 不引入第三方依赖；非法十六进制不写入，保持上次有效颜色。
- 截图：`artifacts/t12/studio-colorpicker.png`。

### 21.4 验证结果（Debug）

- 构建：0 警告 0 错误。
- `--studiolayouttest`：`moved=400,8,480,700`、越界 `0,8,320,700`、撤销一致、列表/详情页模式正确，`ok=true`。
- `--compendiumtest`：466 物种、初始列表页、火属性 52、关键字 1、点击进详情、迪莫 53 技能/5 形态、进化火神，`ok=true`。
- `--studiotheme`：buttonOk/radarOk、圆角 20、字号 40、accent 覆盖，`ok=true`。
- `--studiotest`：466/621、草稿编辑/撤销、1100/980，`ok=true`。
- 截图：`studio-layout-moved.png`（hero 移到特性卡上方仍完整）、`studio-colorpicker.png`。

### 21.5 已知限制

- 直接操作是卡片级；单个按钮/chip/雷达/文字块不能独立于卡片自由摆放。
- 未做吸附辅助线优先级/多选/框选；重叠只提示不阻止。
- 取色器不提供屏幕吸管；预设色板 + RGB/HSV 已覆盖常用场景。
- 不跑录制回归（用户明确要求）。

---

## 22. 卡内子元素自由拖动（2026-12-05）

### 22.1 能力

- 布局编辑器详情页预览中，可直接点选并拖动卡片内的命名子元素；点击空白处仍是拖整张卡片，拖 8 个手柄仍是缩放卡片。
- 选中子元素后，右栏“卡内元素位置（直接拖）”显示 `hero / radar X=40 Y=24`，可“重置选中元素位置”；选中目标有橙色虚线框。
- 支持的元素：
  - `hero`：`back`、`icon`、`badge`、`prev`、`next`、`name`、`dex`、`types`、`description`、`radar`、`total`；
  - `abilities`、`evolution`、`variants`、`skills` 各一个 `content` 块（移动整块内容，不拆到单条技能）。
- 拖动沿用 8px 吸附（Alt 临时关闭）；偏移夹紧在 ±800，`0,0` 自动删除记录。
- 偏移在 1100 自由画布生效；980 流式兜底自动忽略偏移，避免窄屏错位。

### 22.2 数据契约

`layout@1` 新增可选 `elements` 数组，缺省为空：

```json
"elements": [
  { "card": "hero", "element": "radar", "x": 40, "y": 24 }
]
```

- `card` 为卡片 id，`element` 为该卡片内的元素 id；同一 `(card,element)` 只保留一条。
- 加载时 `Normalize` 去重、夹紧、删除零偏移；保存时只写非零项。
- 元素偏移不改变卡片坐标/尺寸，也不参与卡片测量；允许元素移出卡片内容区（超出部分由详情页滚动查看）。

### 22.3 实现方式

- 不使用绝对定位重写卡片模板，避免破坏原流式布局；给命名子元素加 `Tag="elem:{card}:{element}"`，应用 `TranslateTransform`。
- `CompendiumCanvas.Editing`：
  - 命中：从 `OriginalSource` 向上找 `Tag`，命中元素进入 `ElementMove`，否则进入卡片 `Move`；
  - `SelectElement/ResetElement/MoveElementForTest/HasElementTargetForTest`；
  - 选中元素用 `ElementSelectionAdorner` 画虚线框。
- `CompendiumView`：`ApplyElementOffsets()` 遍历 `EnumerateElementTargets()`；构造、`LoadLayout`、`LayoutEdited`、尺寸变化时重应用。
- `LayoutEditorWindow`：右栏按钮“卡内元素位置（直接拖）”、`ElementPosText`、重置按钮；`SyncSelectionFromCanvas` 同步坐标。

### 22.4 验证结果（Debug）

- 构建：0 警告 0 错误。
- `--studiolayouttest`：`elementOffset=40,20`、`savedElement=40,20`、`selectedElement=hero/radar`、`radarTransform=40,20`、`elementTargets=true`、`flowRadar=none`，`ok=true`。
- `--compendiumtest`：466 物种、列表/详情、筛选、点击进入、迪莫详情均通过。
- 截图：`artifacts/t12/studio-layout-element.png`（右栏 `hero / radar X=40 Y=24`，雷达带虚线选中框，已向右下移动）。

### 22.5 已知限制

- 偏移是固定像素，不随卡片缩放/宽度自适应；980 流式模式直接忽略偏移。
- 只映射上述元素；特性条目、进化单卡、变体 chip、技能行暂不能单独拖动（移动的是内容块整体）。
- 未做元素级撤销、未做多选/框选、未做元素层级（Z）调整。
- 不跑录制回归（用户明确要求）。

---

## 23. 雷达可直接拖动与逐轴数值颜色（2026-12-05）

### 23.1 问题与修复

- 现象：布局编辑器里点不中雷达，无法拖动；§22 映射了 `hero/radar`，但 `StatRadar` 构造函数把 `IsHitTestVisible` 设为 `false`，整块雷达不参与命中。
- 修复：
  - `IsHitTestVisible = true`；
  - `OnRender` 先画一个与控件等大的透明矩形（`Brushes.Transparent`），保证六边形外的空白区域也能被命中；
  - 保留 `Tag="elem:hero:radar"`，画布的“先元素、后卡片”命中逻辑不变。
- 现在在详情页预览中直接点雷达即可选中，拖动时右栏显示 `hero / radar X=… Y=…`，并有橙色虚线框。

### 23.2 逐轴数值颜色

`theme@1 → elements.colors` 新增 6 个颜色，默认与六轴顶点同色：

| token | 轴 | 默认 |
| --- | --- | --- |
| `radarValueHp` | 生命 | `#5BAE63` |
| `radarValueAtk` | 物攻 | `#D9563F` |
| `radarValueSpa` | 魔攻 | `#8A63C9` |
| `radarValueSpe` | 速度 | `#3A82C4` |
| `radarValueSpd` | 魔防 | `#6B5AB0` |
| `radarValueDef` | 物防 | `#E08A3C` |

- `StatRadar` 按六轴顺序读取 `Theme.E.radarValueHp/Atk/Spa/Spe/Spd/Def`；旧 `radarValue` 保留为 fallback。
- 布局编辑器右栏“六边形雷达”下提供六行“生命数值/物攻数值/…”，点色块打开取色器，实时预览；保存写入工作区 `ui/theme.json`。
- 数值与轴标签仍分层绘制：数值在上、轴名在下，颜色只影响数值。

### 23.3 验证

- 构建：0 警告 0 错误。
- `--studiotheme`：`radarColorsOk=true`（`#112233`/`#445566` 覆盖生效）、`radarOk=true`（含 `RadarHitTestForTest`），`ok=true`。
- `--studiolayouttest`：`elementOffset=40,20`、`savedElement=40,20`、`flowRadar=none`，`ok=true`。
- 截图：
  - `artifacts/t12/studio-radar-theme.png`：雷达被选中（虚线框），右栏显示 `hero / radar X=0 Y=0` 与六轴颜色行；
  - `artifacts/t12/radar-colors.png`：主程序中六轴数值分别为绿/红/紫/蓝/蓝紫/橙。

### 23.4 已知限制

- 只能改数值颜色；轴标签、轴名、网格、填充仍由各自 token 控制。
- 颜色是全局主题，不是单只精灵/单个雷达实例的覆写。
- 雷达仍只能整体拖动，不能单独拖动某个顶点数值。

---

## 24. 消失修复、快捷键与新建元素（2026-12-05）

### 24.1 卡片应用尺寸后消失

- 根因：`OnApplyInspector` 里的 `item.Visible = VisibleCheck.IsChecked != false && item.Id != "hero";`
  把详情头部强制设为不可见；拖动/缩放后点“应用数值”即触发。
- 修复：hero 始终可见；`CompendiumCanvas.Refresh()` 与 `OnLayoutChanged` 同时
  `InvalidateMeasure/Arrange/Visual`，选中框不再停留在旧尺寸。
- 自检：`heroVisibleAfterApply=true`、`heroAfterApply="400,8,480,420,z1"`。
- 高度受限原因（已修）：`NormalizePage` 曾对 hero 强制 `H>=700`，改宽不触发、改高会被拉回 700；
  现已移除该强制值，hero 可自由设置高度。高度过小时总种族值/雷达会被卡片裁切，由用户自行调整。

### 24.2 快捷键

| 键 | 模式 | 说明 |
|---|---|---|
| Q | 选择 | 点击卡片/卡内元素，只选中不拖动 |
| W | 移动 | 拖动选中项；卡内元素走 `elements` 偏移，卡片走 `x/y` |
| E | 旋转 | 左右拖动，0.5°/px，范围 ±180° |
| R | 缩放 | 上下拖动，0.2–3.0 倍 |
| Ctrl+Z | 撤销 | 回到上一步布局；最多保留 50 步 |
| Del | 删除 | 卡内元素写入 `hidden=true`（可用重置恢复）；新建元素直接移除 |

- 撤销栈在每次拖拽开始/应用数值/删除/新建前压入整份 `layout@1` 快照；
  超过 50 步时丢弃最旧一条，Ctrl+Z 在输入框内不拦截（保留文本撤销）。

- 旋转/缩放同时写 `Rotation`/`Scale`（`layout@1` 的 `items[]` 与 `elements[]` 同名属性），
  卡片和卡内元素都支持；渲染用 `TransformGroup`（Scale→Rotate→Translate），原点居中。
- 980 流式布局忽略变换，避免窄屏内容溢出。

### 24.3 新建画布元素

- 入口：布局编辑器工具栏“新建元素…”。
- 类型：文本标签、矩形/色块、按钮（静态）、图片、数据绑定文本。
- 数据绑定：`{name}` 名称、`{dex}` 编号、`{total}` 总种族值，切换精灵时刷新。
- 新建项写入 `layout@1.items[]`，`kind` 为 `text/rect/button/image/data`，带
  `text/background/foreground/fontSize/imagePath/dataBinding/rotation/scale`；
  画布按 `kind` 动态生成子控件，复用卡片的选中/拖动/缩放/旋转/Del。
- 图片路径保存为绝对路径（v1 限制）。

### 24.4 验证结果（Debug）

- 构建 0 警告 0 错误。
- `--studiolayouttest`：`heroVisibleAfterApply=true`、`radarRotated="40,20;30;1"`、
  `radarScaled="40,20;30;1.3"`、`customVisuals=1`、`customDeleted=true`、
  `customVisualsAfter=0`、`ok=true`。
- `--newelementshot` 生成 `artifacts/t12/studio-newelement.png`；`--studiolayoutshot detail:1`
  生成 `artifacts/t12/studio-layout-element.png`。
- 按用户要求不跑录制回归。

### 24.5 已知限制

- 旋转/缩放的选中框仍按未旋转矩形绘制，斜置时手柄位置会偏移。
- 新建元素默认放在详情页 (40,40)，暂不能指定插入到某张卡片内部。
- 图片为绝对路径，换机器需重新选图；数据绑定只支持三个占位符。
- 内置卡内元素删除后是 `hidden`，不是物理删除；重置会恢复。

---

## 25. Studio 重构第一阶段：图层树与检查器标签页（2026-12-05）

用户反馈 Studio 功能堆叠、布局/样式/数据概念混在一起。第一阶段先把“设计”收成一个即时设计式工作区：

- 顶部工具栏：页面、画布尺寸、吸附、缩放、撤销、新建、保存。
- 左栏：`TreeView` 图层树，卡片为根、卡内元素（返回/编号角标/立绘/上一个/下一个/名称/编号/属性/描述/雷达/总种族值）为子节点；点树或点画布互通选中。
- 中栏：1100 真实图鉴画布；980 流式只读。
- 右栏：`TabControl` 拆“布局 / 样式”。“布局”只放 X/Y/宽/高/Z、显示/锁定、应用、置顶/置底、实际渲染；“样式”放卡内元素位置与全局元素样式，元素样式默认折叠。
- 页头改为“设计器 · 图层 / 画布 / 属性”，卡内元素全局样式不再常驻展开。

### 25.1 验证

- 构建 0 警告 0 错误。
- `--studiolayouttest ok=true`（含图层树宽度、选中/偏移/撤销/两页断言）。
- `--studiotest ok=true`。
- 截图：`artifacts/t12/studio-layer.png`。

### 25.2 下一步

- `layout@2`：把 `items + elements` 合并成真正的父子节点树，图层树可直接增删/改名。
- 把数据、图片、主题从独立窗口收进同一个 Studio 外壳的顶部标签页。
- 画布平移/缩放已有基础（ZoomCombo + ScrollViewer），继续补“适应窗口/100%/空格拖拽”。

### 25.3 已知限制

- 当前仍是 `layout@1` 的“卡片 + 偏移层”，图层树子节点是只读展示，不能改名/重排/直接新增到某张卡片。
- 数据/图片/主题仍是独立窗口；第一阶段只完成设计器内部收拢。

---

## 26. layout@2 节点树（2026-12-05）

`layout@2` 把原先“扁平卡片 + 卡内元素偏移”的 `layout@1` 文档组织成页面树：

```json
{
  "schema": "layout@2",
  "pages": [
    { "id": "list", "canvas": {...}, "flowOrder": ["list"],
      "nodes": [ { "id": "list", "type": "card", "x": 0, "y": 0, "w": 846, "h": 688, "children": [] } ] },
    { "id": "detail", "canvas": {...}, "flowOrder": ["hero", ...],
      "nodes": [
        { "id": "hero", "type": "card", "x": 0, "y": 0, "w": 846, "h": 700,
          "children": [
            { "id": "radar", "type": "element", "element": "radar", "x": 40, "y": 20, "rotation": 30, "scale": 1.3 }
          ] }
      ] }
  ]
}
```

- `LayoutDocument` 负责 `layout@1` 扁平结构 ↔ `layout@2` 树的互转：卡片/自定义元素是页面 `nodes`，卡内偏移是卡片 `children`，`type=element`，带 `element`、`x/y`、`hidden`、`rotation`、`scale`。
- `LayoutStore.Load` 按 `schema` 自动识别：`layout@1` 旧文件继续可读；`layout@2` 转树后展平给现有画布。
- `LayoutStore.Save` 统一写 `layout@2`，旧文件仍先备份。
- 运行时渲染不变（`CompendiumCanvas` 仍按展平后的卡片坐标），因此不改变图鉴视觉与 980 兜底。

### 26.1 验证

- `--studiolayouttest`：`savedHero=400,8,480,420`、`savedElement=40,20`、`reloadSchema=layout@2`、`ok=true`。
- 保存文件实测顶层为 `"schema": "layout@2"`，`pages[0].nodes[0].children` 携带雷达元素。
- 构建 0 警告 0 错误；`--studiotest ok=true`。

### 26.2 图层操作

- 右键图层：重命名自定义图层、上移一层、下移一层、删除。
- 内置卡片不能重命名；删除内置卡片等价于隐藏，可通过“重置全部”恢复。
- 删除卡内元素写 `hidden=true`，重置选中元素可恢复。
- 图层按 Z 从高到低展示，上移/下移会同步改变画布叠放与检查器 Z 值。
- 自定义图层删除直接移出当前页面；卡内子元素仍由卡片的 `children` 承载。

### 26.3 画布缩放/平移

- 缩放：50% / 75% / 100% / 125% / 150% / 200%，或 `Ctrl + 滚轮` 逐级缩放。
- 平移：鼠标中键拖动画布，或在画布边缘使用滚动条。
- 缩放只影响编辑视图，不写入 `layout@2`，运行时仍按 1:1 渲染。

### 26.4 已知限制

- 图层树暂不支持拖拽排序、框选多选、成组。
- 运行时仍按扁平卡片渲染，`layout@2` 先解决“文档与图层”的树结构，逐控件自由排版留到后续。

---

## 27. 统一工作台（2026-12-05）

Studio 默认启动改为 `StudioShellWindow`，顶部固定四个标签页：

![统一工作台](images/workbench.png)

| 标签 | 内容 | 实现 |
|---|---|---|
| 设计 | 图层树 / 画布 / 属性 | `LayoutEditorWindow` |
| 数据 | 精灵、技能、学习表、草稿、发布 | `StudioWindow` |
| 图片 | 图标替换、裁剪、备份、批量导入 | `ImageLibraryWindow` |
| 主题 | 颜色 / 圆角 / 间距 / 字号 | `ThemeEditorWindow` |

### 27.1 实现方式

- 主窗口只负责标签栏、工作区路径、状态栏和内容区。
- 四个编辑器仍是现有窗口，启动时以 `WindowStyle=None`、`ShowInTaskbar=false`、`Owner=主窗口` 挂到内容区，按内容区屏幕坐标定位并跟随主窗口移动/缩放。
- 这样不需要把 1000+ 行的编辑器代码改写成 `UserControl`，也不会改变现有自检与手动入口。
- 切换标签时只显示当前编辑器，其余 `Hide()`；主窗口最小化时全部隐藏，恢复时再显示当前页。
- 关闭主窗口会关闭全部子编辑器；数据编辑器关闭后下次切回会重新创建。

### 27.2 验证

- `--shelltest`：设计/数据/图片/主题四页均可见，设计子窗口 `1505×799`，`childCount=4`，`ok=true`。
- `--studiolayouttest`、`--studiotest`、`--studiotheme` 仍通过。
- 构建 0 警告 0 错误。

### 27.3 已知限制

- 子编辑器是独立 HWND，不是真正的同一视觉树：主窗口截图不会包含子窗口内容；Alt+Tab 可能单独出现（已设 ShowInTaskbar=false）。
- 拖动主窗口时子窗口跟随可能有一帧延迟。
- 主题编辑器在主窗口中保存后，设计器的主题预览需要重新打开设计标签才完全刷新。

---

### 变更记录

| 版本 | 日期 | 说明 |
|---|---|---|
| v0.1 | 2026-12-05 | 初稿：目标、三块能力、运行时配置路线、E0–E8 推进顺序、开放问题 |
| v0.2 | 2026-12-05 | 确认独立 Studio、区块级自由画布（整个图鉴页）、980 流式兜底、E1 先行、主题/数据策略；细化 `layout@1` 与 E1/E6 |
| v0.2.1 | 2026-12-05 | 记录 E1 实施进展、默认布局、自检结果与限制 |
| v0.2.2 | 2026-12-05 | 记录 E2 Studio 骨架、只读预览、自检结果与限制 |
| v0.2.3 | 2026-12-05 | 记录 E3 数据录入：草稿包、精灵/技能/学习表编辑、撤销、校验、备份应用 |
| v0.2.4 | 2026-12-05 | 记录 E4 图片替换：图片库、裁剪、备份恢复、批量导入与失败清单 |
| v0.2.5 | 2026-12-05 | 记录 E5 主题编辑与新增精灵：token 全量接入、主题编辑器、自检与限制 |
| v0.2.6 | 2026-12-05 | 记录 E6 布局编辑：区块自由画布、拖拽/缩放/吸附/对齐线、检查器、撤销、保存与验证 |
| v0.2.7 | 2026-12-05 | 记录 E7 卡内元素全局样式：按钮/chip/进化卡/雷达/文字 token、右栏实时编辑、雷达标签修正与自检 |
| v0.2.8 | 2026-12-05 | 记录拖动遮挡修复（选中卡片置顶）、卡片直接移动/缩放、简易取色器与自检 |
| v0.2.9 | 2026-12-05 | 记录卡内子元素自由拖动：`elements` 偏移、直接点选/拖动/重置、选中虚线框、980 忽略偏移与自检 |
| v0.2.10 | 2026-12-05 | 修复雷达无法命中/拖动；新增六轴数值独立颜色 token 与编辑器色块 |
| v0.2.11 | 2026-12-05 | 修复应用卡片尺寸后 hero 消失；新增 Q/W/E/R、Del、旋转/缩放、新建文本/色块/按钮/图片/数据绑定元素 |
| v0.2.12 | 2026-12-05 | 布局编辑新增 Ctrl+Z，撤销栈固定保留最近 50 步 |
| v0.2.13 | 2026-12-05 | 移除 hero 高度强制 700，修复只能改宽不能改高 |
| v0.3.0 | 2026-12-05 | Studio 重构第一阶段：图层树、布局/样式标签页、选中联动；记录 layout@2 与统一外壳后续计划 |
| v0.3.1 | 2026-12-05 | 落地 layout@2 节点树：页面→节点→子元素，兼容 layout@1 读取，保存统一写 v2 |
| v0.3.2 | 2026-12-05 | 新增统一工作台外壳：设计/数据/图片/主题四标签页，默认启动进入工作台 |
