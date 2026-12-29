---
name: pptx
description: 创建、读取、编辑 PowerPoint 演示文稿（.pptx）：根据主题或大纲成稿、检查已有幻灯片结构与文字、改单页内容。交付演示文稿时使用。
tags: office, pptx, slides
allowed_tools: read, write, edit, bash
---
# 演示文稿（.pptx）

## 第 1 步：依赖检查

运行 `bash`：`python -c "import pptx; print(pptx.__version__)"`；失败时回复第一条写：
`缺少 python-pptx，请先运行: python -m pip install python-pptx`

## 读取已有演示文稿

遍历 `prs.slides`，按页输出：版式名、每个形状的类型与文本（只取前 80 字）、表格行列数。用于回答「讲什么/第几页有什么/结构如何」。

## 生成演示文稿

1. 先在大纲里定页：封面 + 3~7 页正文（每页「标题 + 3~5 条要点」）+ 结尾页。
2. 设置 16:9：`prs.slide_width = Inches(13.333)`，`prs.slide_height = Inches(7.5)`。
3. 每页新建 slide（layout 4 或 6 的空白/标题版式），标题字号 ≥ 28pt，正文 ≥ 16pt；要点超过 5 条就拆页。
4. 不要在一页里塞大段文字；需要数据时用简单表格形状展示。
5. 保存到明确路径，`print` 页数与每页标题。

## 编辑已有演示文稿

按 `len(prs.slides)` 或用户给的页码定位，修改目标 shape 的 `text_frame.text`（仅当 shape 有文本框），避免清空整页；另存副本后输出改动页清单。

## 验收与失败处置

- 验收：重新打开生成文件，核对页数与文件大小 > 0，给出绝对路径。
- 失败：把「错误原因 + 一条修复命令」放在输出最前面；缺 `pptx` 时不产出任何 .pptx 文件。
