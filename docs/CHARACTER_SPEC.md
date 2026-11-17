# 角色资源规格（生图 / 拆分图层 / 接入游戏）

> 这份文档是给「AI 生图 + 图层拆分」用的**硬规格**。里面的数字都是当前管线里被代码直接依赖的，
> 改动前先看第 6 节「这些数字被谁用着」。

---

## 0. 一图看懂链路

```
AI 生图 / 手绘
   ↓  按第 1~2 节的画布与图层规格产出
art-bake/characters/<ID>/layers/{head,eyes,mouth,decor,body}.png     ← 源素材（400×1200，完全对齐）
   ↓  烘焙脚本（把四层合成 → 按头底裁 440×440 → 旋转 90° → 缩到 256×256）
Assets/Resources/Baked/skin_<id>.png + skins.json                    ← 游戏真正吃的产物
   ↓  运行时
ArenaArt.Keys.Skin("<id>") → Baked/skin_<id>  → 画在蛇头位置（尺寸 3.777×headRadius，随朝向旋转）
```

---

## 1. 源素材目录结构

每个角色一个文件夹，ID 用 `<字母><数字>_<英文代号>`（例如 `A1_spicy`、`B4_gamer`）。

```
<ID>/
├─ preview.png                （可选）效果预览，不被管线读取
└─ layers/
   ├─ assembled.png           （可选）五层合成预览，不被管线读取
   ├─ head.png                ★ 头底（脸 + 头部轮廓），决定尺寸基准
   ├─ eyes.png                ★ 眼睛层
   ├─ mouth.png               ★ 嘴 + 舌头层
   ├─ decor.png               ★ 装饰层（头巾 / 耳机 / 发饰…）
   ├─ body.png                ★ 身体层（只取平均颜色，**形状不用**）
   ├─ eyes.svg / mouth.svg    （可选）矢量源，不被管线读取
   └─ …                       多余的文件不影响
```

`★` = 必需。少任何一层，烘焙会失败或该层变空白。

---

## 2. 画布与图层硬规格

| 项 | 值 | 说明 |
|---|---|---|
| 画布尺寸 | **400 × 1200 px** | 竖向长条；所有层**同一尺寸** |
| 格式 | **PNG，8bit RGBA，透明背景** | 不要白底，不要 JPG |
| 对齐 | 所有层**逐像素对齐** | 拆层时不要各自裁剪或居中 |
| 朝向 | **脸朝下（+y）**，舌头在头下方 | 烘焙时会整体旋转 90° 让脸朝 +x |
| 背景 | 全透明 | 不要投影/外发光超出画布 |

### 头部基准（**最关键的一条**）

| 项 | 值 |
|---|---|
| 头底（`head.png`）可见区域 bbox | **x 75–322 / y 786–1044** |
| 头底尺寸 | **247 × 258 px**（宽 × 高） |
| 头底中心 | **(198.5, 915)** |
| 允许偏差 | 中心 ±4 px、尺寸 ±6 px；**超出就要重新标定**（见第 6 节） |

> 为什么这么死：运行时所有角色的头是**同一个世界尺寸**（3.777 × headRadius），
> 换算比例就是 `头底宽 / 440`。头底画大了/小了，这个角色在游戏里就会整体变大/变小。

### 装饰的边距与裁切

| 项 | 值 |
|---|---|
| 允许外扩 | 以头底中心为圆心，**半径 ≤ 216 px** |
| 超出部分 | **会被裁掉**（烘焙时裁 440×440 方框） |
| 实测最外扩 | `B4_gamer` 耳机：x 31–368；`B3_miser` 头饰：y 699–1111 |

装饰（帽子/耳机/角/花）可以贴到画布边缘，**只要不超出 216 半径**就不会被切。

---

## 3. 身体层（`body.png`）的特殊说明

游戏里的蛇身是**按路径描边画的**，不是贴图，所以：

- `body.png` **只用来取平均颜色**（所有 alpha > 200 的像素的 RGB 均值）→ `skins.json` 的 `bodyColor`
- 形状、渐变、花纹**都不会被使用**
- 生图时给一条**纯色胶囊**即可（或干脆整块纯色），别指望身体贴图会显示

---

## 4. 简化规格（如果 AI 产不出对齐的五层）

如果生图管线难保证「五层逐像素对齐」，可以用**单图规格**，我这边改一处烘焙入口就能吃：

| 项 | 值 |
|---|---|
| 画布 | **512 × 512**，透明背景 |
| 内容 | **只有头部**（脸 + 眼睛 + 嘴 + 装饰合成好的一张） |
| 朝向 | **脸朝右（+x）**，即舌头/下巴指向右侧 |
| 头底直径 | 约 **画布宽的 62%**（≈318 px），水平垂直居中 |
| 装饰 | 可在头周围外扩，但**不超出画布** |

> 这种图**不需要旋转、不需要拆层**，直接进 `Assets/Resources/Baked/skin_<id>.png` 即可。
> 代价：眼睛/嘴不能单独换表情（游戏目前也不需要）。

---

## 5. 生图 prompt 模板（可直接改词复用）

**五层版（每层单独出图，靠后期对齐）**

```
Character concept: <角色设定，例如 火辣辣的美食家 / 戴耳机的游戏宅>
Style: cute cartoon snake head, thick dark outline (~8px), flat cel shading,
       big glossy eyes, simple mouth, no gradients, no photo texture
View: front view, face pointing DOWN, tongue below the head
Background: fully transparent
Canvas: 400x1200, head occupies the lower part, head width 247px,
        head center at (198.5, 915)
Constraints: no drop shadow outside the head, decorations within 216px radius
```

**单图版（推荐给 AI 直接出成品）**

```
Cute cartoon snake head, front view, facing RIGHT,
thick dark outline, flat colors, big expressive eyes, small mouth with tongue,
optional accessory (bandana / headphones / crown),
transparent background, centered, head diameter ~62% of canvas,
square 512x512, no shadow, no text
```

---

## 6. 这些数字被谁用着（改之前必看）

| 数字 | 被谁依赖 | 改了会怎样 |
|---|---|---|
| 头底 bbox 75–322 / 786–1044 | 烘焙脚本的裁剪框（440×440 居中于 (198.5,915)） | 头会偏/被切 |
| `440 / 247 = 1.78` | `PresConst.SkinHeadSizeMul = 3.777` | 头整体变大变小 |
| `headFrac = 0.5614` | `skins.json`（当前未被运行时读取，仅留档） | 无影响 |
| `bodyColor` | `Renderer.SkinFor()` 给身体描边上色 | 身体颜色不对 |
| 图层名 `head/eyes/mouth/decor` | 烘焙脚本按名读取 | 缺层 → 该层空白 |
| 旋转 90° | 源图脸朝下 → 运行时脸朝 +x | 头会侧着/倒着 |

---

## 7. 新增一个角色的完整步骤

1. 建目录 `art-bake/characters/<ID>/layers/`，放入 `head/eyes/mouth/decor/body` 五张 PNG（按第 2 节规格）
2. 跑烘焙（这一步会把四层合成、裁 440×440、旋转 90°、缩到 256×256，并把主色写进 `skins.json`）：
   ```powershell
   python tools/bake_skins.py
   ```
3. 打开 Unity 编辑器（会自动导入新 PNG）
4. 游戏里：**设置 → 角色** 行会多出一项（运行时读 `skins.json`，不用改代码）
5. NPC 会在下一局自动从角色池里洗牌分配

---

## 8. 当前已接入的 10 个角色

| id | 名称 | 身体主色 (RGB) |
|---|---|---|
| `a1_spicy` | A1_spicy | 226, 137, 71（橙） |
| `a2_shy` | A2_shy | 128, 200, 187（薄荷） |
| `a3_gym` | A3_gym | 129, 204, 97（草绿） |
| `a4_drama` | A4_drama | 185, 80, 193（紫红） |
| `a5_lazy` | A5_lazy | 113, 189, 179（青灰） |
| `b1_boba` | B1_boba | 161, 110, 209（紫） |
| `b2_selfie` | B2_selfie | 182, 172, 173（灰） |
| `b3_miser` | B3_miser | 207, 167, 67（金） |
| `b4_gamer` | B4_gamer | 121, 136, 227（蓝紫） |
| `b5_diva` | B5_diva | 209, 133, 174（粉） |

---

## 9. 已知限制

1. **单张静态头图**：不眨眼、不吐信、不张嘴（程序化头才有这些动效），只跟随位置/朝向/大小
2. **无颈片**：头与身体的接缝在急转弯时可能露出身体边缘
3. **头图上限**：`ArenaArt.MaxBuckets = 24`，每张不同贴图占一个渲染批次；同屏最多 8 个角色 + 背景/食物/道具约 11 张 → 加到 **12 个角色以内**安全，再多要重新评估
4. **双人模式**：两名玩家共用同一个「角色」设置
