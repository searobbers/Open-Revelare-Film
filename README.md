<p align="center">
  <img src="src/OpenRevelare.Gui/Assets/icons/app-128.png" width="96" alt="Open-Revelare-Film">
</p>
<h1 align="center">Open-Revelare-Film</h1>
<p align="center"><b>为 135 和 120 胶卷设计的数字暗房</b><br>把翻拍的 RAW 或扫描的 TIFF 整理成卷，切分半格、校准颜色，再逐张修片或整卷导出。</p>
<p align="center">
  <a href="CHANGELOG.md"><img alt="版本 1.1.0" src="https://img.shields.io/badge/Film-1.1.0-F47A35"></a>
  <a href="LICENSE"><img alt="GPL-3.0-only" src="https://img.shields.io/badge/license-GPL--3.0--only-383838"></a>
</p>
<p align="center">
  <a href="docs/handbook/README.md">中文图解手册</a> ·
  <a href="https://github.com/searobbers/Open-Revelare-Film/releases">版本发布</a> ·
  <a href="README.zh-CN.md">技术与构建</a> ·
  <a href="README.en.md">English</a>
</p>

![图库中的 120、135 半格和 135 全格胶卷及右侧筛选栏](docs/assets/film-library.png)

## 从第一卷开始

1. **建卷**　点「新建卷」，选择文件或文件夹。填写胶片规格、型号和翻拍光源。选 135 或 120 后，型号列表会按规格筛选。
2. **定画面**　先校正方向。如果一次扫描了两张半格，用剪刀自动识别片间边界，检查红色丢弃区，按回车生成可单独调整的帧。
3. **校准**　把校色框放在有效画面内，排除齿孔和片边。整卷光源稳定时先用「自动（整卷）」，个别偏色的照片再用「自动（单张）」。
4. **修片与导出**　检查影调和颜色，按需同步设置。先导出一张样片，确认效果后再导出整卷。保留原片和 `.ncproj` 工程，随时可以重新调整。

[跟着截图完成第一卷](docs/handbook/README.md#first) · [如何备份工程](docs/handbook/README.md#archive)

| 负片视图 | 校准后的正片 |
| :---: | :---: |
| ![查看底片原始颜色](docs/handbook/images/negative.png) | ![关闭框线后查看正片](docs/handbook/images/hidden.png) |

## 拆分扫描条，逐帧控制颜色

| [切分半格](docs/handbook/README.md#split) | [框选校色](docs/handbook/README.md#calibration) |
| --- | --- |
| ![自动切分和待丢弃的部分](docs/handbook/images/split-auto.png) | ![拖动校色框排除片边](docs/handbook/images/region.png) |
| 支持横竖切分、移动切线和手动切换保留区。批量自动切分会逐帧找边。 | 确认裁切或切分会清除整卷共享校色框。再次运行自动校准时，按各帧当前构图取样。 |

## 四种分析图

用同一张照片切换视图，分别检查影调分布、局部亮度、通道关系和色偏。[查看读图示例](docs/handbook/README.md#scopes)

| 直方图 | 波形图 |
| --- | --- |
| ![RGB 直方图](docs/handbook/images/scope0.png) | ![带 5% 和 95% 参考线的波形图](docs/handbook/images/scope1.png) |
| 看暗部与高光是否在两端堆积。 | 横轴对应画面左右位置，5% 和 95% 参考线帮助定位接近两端的区域。 |
| **RGB 分量图** | **矢量示波器** |
| ![红绿蓝与亮度通道](docs/handbook/images/scope2.png) | ![两倍放大的矢量示波器](docs/handbook/images/scope4.png) |
| 并排比较 R、G、B 与亮度，观察中性区域是否有通道偏移。 | 十字线和每隔 10% 的同心圆标出方向与幅度。切换 2× 可看清圆心附近的细微偏色。 |

## 整卷工作流

| 功能 | 用法 |
| --- | --- |
| [图库与暗盒](docs/handbook/README.md#library) | 按顺序浏览胶卷，滚轮或触控板滑动画面时暗盒保持固定。记录相机、地点和拍摄日期。 |
| [底片校准](docs/handbook/README.md#modes) | 调整片基、黑白端和逐通道密度，支持吸管取样和方向键微调。 |
| [成片调整](docs/handbook/README.md#finish) | 调整曝光、白平衡、反差、饱和度与色调曲线。 |
| [PURENeg 除尘](docs/handbook/README.md#dust) | 后台处理时可继续修其他帧，缩略图上的刷子显示进度。 |
| [同步](docs/handbook/README.md#sync) | 选择目标帧和操作。复制校准值可以保持同一组设置，选「自动（单张）」则让每帧独立计算。 |
| [输出](docs/handbook/README.md#output) | 导出 JPEG、TIFF、HEIC 或线性 DNG，按需使用 HDR，或生成带暗盒和边字的整卷印样。 |

| 选择要同步的调整 | 整卷印样 |
| :---: | :---: |
| ![同步面板](docs/handbook/images/sync.png) | ![胶卷印样](docs/handbook/images/print.png) |

## 版本与来源

**Open-Revelare-Film 1.1.0** 使用独立版本号。启动检查和「帮助 → 检查更新」只读取[本仓库正式发布的 Film 版本](https://github.com/searobbers/Open-Revelare-Film/releases)，标签格式为 `film-v1.1.0`。草稿、预发布版和上游版本不会触发提醒。

本项目基于 [Toshihiko-Lin/Open-Revelare](https://github.com/Toshihiko-Lin/Open-Revelare) 开发，保留原有工程格式。感谢上游作者和贡献者。代码采用 [GPL-3.0-only](LICENSE)，集成组件及可选模型另见[第三方声明](THIRD_PARTY_NOTICES.txt)。
