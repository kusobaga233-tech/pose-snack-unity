<title>百变贪吃蛇 · 开发计划</title>

依据《**10xx 百变贪吃蛇 · 开发文档**》与工程内未完成清单编制。原则是**先能发、再更好、最后扩展**：把已完成的东西验成确定能跑，再补平台硬门槛，最后做玩法扩展。

# 1. 现状基线

| 维度 | 状态 |
|-|-|
| 核心玩法 | 已完成 —— 标题 → 举手 → 120 秒一局 → 结算比高 → 再来一局的完整闭环，双人分屏、5 风格 AI、Android TV 出包 |
| 构建发布 | APK 已出（约 56 MB），**尚未装机验收** |
| 平台必需 | 音频、多语言、存档持久化 **三项均未接** |
| 扩展玩法 | 常驻大厅 / 排位 / 缩圈 / 双蛇 / AI 批量定级 **均未开始** |
| 主要风险 | 真机验收未做，是唯一可能推翻现有实现的环节 |

# 2. 阶段与顺序

| 阶段 | 目标 | 前置 |
|-|-|-|
| M1 真机验收与收口 | 把已完成的东西验成「确定能跑」，顺手补掉小缺口 | — |
| M2 平台补齐 | 达到上架硬门槛：音频、多语言、存档 | M1 |
| M3 体验打磨 | 补掉已知手感与表现短板 | M1 |
| M4 排位体系 | 从「单局排名」升级为「长期排位」 | M2（需要持久化） |
| M5 战斗变体 | 增加对局变化与单人双蛇操作 | M3（表现层稳定） |

M2 与 M3 可并行；M4 必须等 M2 的存档落地；M5 放最后，允许整段裁剪。

# 3. 任务分解

## M1 真机验收与收口

<table><colgroup><col/><col/><col/></colgroup><thead><tr><th vertical-align="top">任务</th><th vertical-align="top">交付物</th><th vertical-align="top">人日</th></tr></thead><tbody><tr><td vertical-align="top">执行真机验收集（17 项）</td><td vertical-align="top">验收报告 + 问题清单</td><td vertical-align="top">3</td></tr><tr><td vertical-align="top">真机暴露问题修复</td><td vertical-align="top">修复清单（含回归）</td><td vertical-align="top">6</td></tr><tr><td vertical-align="top">结算页玩家头像</td><td vertical-align="top">输入层暴露相机纹理 + UI 接入</td><td vertical-align="top">2</td></tr><tr><td vertical-align="top">局内中央提示</td><td vertical-align="top">复活倒计时、举手提示</td><td vertical-align="top">1</td></tr><tr><td vertical-align="top">启动失败分类细化</td><td vertical-align="top">权限被拒 / 无设备 / 被占用 分开提示</td><td vertical-align="top">2</td></tr><tr><td vertical-align="top">NPC 造型与食物素材决策落地</td><td vertical-align="top">要么接入、要么删除，并清死素材</td><td vertical-align="top">2</td></tr><tr><td vertical-align="top">待拍板项落地</td><td vertical-align="top">视口口径、存档键、目标帧率、横竖屏</td><td vertical-align="top">2</td></tr><tr><td colspan="2" vertical-align="top">小计</td><td vertical-align="top">18</td></tr></tbody></table>

## M2 平台补齐

<table><colgroup><col/><col/><col/></colgroup><thead><tr><th vertical-align="top">任务</th><th vertical-align="top">交付物</th><th vertical-align="top">人日</th></tr></thead><tbody><tr><td vertical-align="top">音频系统接入</td><td vertical-align="top">12 类音效（先程序化合成、后替换成品）+ 静音开关 + 混音层级</td><td vertical-align="top">8</td></tr><tr><td vertical-align="top">多语言</td><td vertical-align="top">文本表改造 + 简中 / 繁中 / 英文 + 字体子集与切换</td><td vertical-align="top">7</td></tr><tr><td vertical-align="top">存档统一</td><td vertical-align="top">设置、角色、历史最佳一份存档</td><td vertical-align="top">2</td></tr><tr><td colspan="2" vertical-align="top">小计</td><td vertical-align="top">17</td></tr></tbody></table>

## M3 体验打磨

<table><colgroup><col/><col/><col/></colgroup><thead><tr><th vertical-align="top">任务</th><th vertical-align="top">交付物</th><th vertical-align="top">人日</th></tr></thead><tbody><tr><td vertical-align="top">强化墙的感知</td><td vertical-align="top">墙体预警分层（距离 / 边缘 / 预判）</td><td vertical-align="top">3</td></tr><tr><td vertical-align="top">吞食表现特效</td><td vertical-align="top">被吞者吸走、残影、碎片朝向</td><td vertical-align="top">4</td></tr><tr><td vertical-align="top">控制臂原点放到肩膀</td><td vertical-align="top">真机 A/B 结论 + 参数定稿</td><td vertical-align="top">2</td></tr><tr><td vertical-align="top">重生找最大空地中心</td><td vertical-align="top">距离场复活点，替代随机撒点</td><td vertical-align="top">2</td></tr><tr><td vertical-align="top">性能优化</td><td vertical-align="top">4K 稳定 60 帧的治理与报告</td><td vertical-align="top">5</td></tr><tr><td vertical-align="top">UI 对齐平台交互规范</td><td vertical-align="top">键位、焦点样式、字号阶梯</td><td vertical-align="top">3</td></tr><tr><td vertical-align="top">结算突破动画打磨</td><td vertical-align="top">动效曲线与音画配合</td><td vertical-align="top">1</td></tr><tr><td colspan="2" vertical-align="top">小计</td><td vertical-align="top">20</td></tr></tbody></table>

## M4 排位体系

<table><colgroup><col/><col/><col/></colgroup><thead><tr><th vertical-align="top">任务</th><th vertical-align="top">交付物</th><th vertical-align="top">人日</th></tr></thead><tbody><tr><td vertical-align="top">AI 10000 名批量定级工具</td><td vertical-align="top">无渲染跑批 + 统计报告，用于标定积分曲线</td><td vertical-align="top">5</td></tr><tr><td vertical-align="top">排位规则</td><td vertical-align="top">单局折算积分、段位、匹配池、结算页扩展</td><td vertical-align="top">8</td></tr><tr><td vertical-align="top">常驻大厅</td><td vertical-align="top">大厅页（角色 / 历史最佳 / 段位）+ 页签导航</td><td vertical-align="top">7</td></tr><tr><td colspan="2" vertical-align="top">小计</td><td vertical-align="top">20</td></tr></tbody></table>

## M5 战斗变体

<table><colgroup><col/><col/><col/></colgroup><thead><tr><th vertical-align="top">任务</th><th vertical-align="top">交付物</th><th vertical-align="top">人日</th></tr></thead><tbody><tr><td vertical-align="top">缩圈</td><td vertical-align="top">圈状态机（走真实时间）+ 墙体重绘 + HUD 提示</td><td vertical-align="top">5</td></tr><tr><td vertical-align="top">双手同屏控双蛇</td><td vertical-align="top">按「手」互斥的绑定模式 + 分臂圆心与角度</td><td vertical-align="top">6</td></tr><tr><td colspan="2" vertical-align="top">小计</td><td vertical-align="top">11</td></tr></tbody></table>

# 4. 关键路径与风险

| 项 | 说明 |
|-|-|
| M1 必须先做 | 它是唯一可能推翻现有实现的环节，结果不可预估，已预留 6 人日修复缓冲 |
| M2 资源前置 | 音频素材制作与多语言翻译**不占开发人日**，需提前外包排期，否则会卡住 M2 收尾 |
| M4 顺序不能倒 | 排位依赖存档与持久化，M2 未完成时排位规则无处落地 |
| M5 可裁剪 | 双手双蛇要改绑定算法与体感数学，是风险最高的一项；时间紧可整段延后 |
| 不做 | 本计划不含 3\~4 人分屏、联网排行榜、皮肤付费体系，属后续版本 |

# 5. 人日估算

| 阶段 | 内容 | 人日 |
|-|-|-|
| M1 | 真机验收与收口 | 18 |
| M2 | 平台补齐 | 17 |
| M3 | 体验打磨 | 20 |
| M4 | 排位体系 | 20 |
| M5 | 战斗变体 | 11 |
| — | **开发小计** | **86** |
| — | 测试与联调（全量回归、双人真机、三轮出包） | 12 |
| — | 缓冲（约 10%） | 9 |
| — | **合计** | **107** |

**周期换算。**按 2 名程序 + 1 名测试 / TA 并行，考虑阶段串行，关键路径约 **10\~12 周**；若只有 1 名程序，约 20\~22 周。

**估算口径。**人日为纯开发与自测工作量，含代码、联调与出包修复；不含音频素材制作、多语言翻译、美术外包资源，这三项需按资源排期另行估算。若 M5 整段延后，可减 11 人日。
