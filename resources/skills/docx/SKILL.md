---
name: docx
description: 创建、读取、编辑 Word 文档（.docx）：报告、合同、公文、说明文档。需要交付 .docx 或检查已有 Word 文件结构时使用。
tags: office, docx, word
allowed_tools: read, write, edit, bash
---
# Word 文档（.docx）

## 第 1 步：依赖检查（必须先做）

运行 `bash`：`python -c "import docx; print(docx.__version__)"`。

- 成功：继续。
- 失败：**回复第一条**写出错误与修复命令，然后停止生成：
  `缺少 python-docx，无法生成 .docx。请先运行: python -m pip install python-docx`

不要用 HTML/RTF 改名为 `.docx` 冒充结果。

## 读取已有文档

用 `bash` 运行 python-docx 摘要脚本，一次输出：段落总数、标题大纲（style 为 Heading 的段落文本）、表格数量与每表行列数、前 20 段正文。只在需要精读某段/某表时再单独读取，不要整篇打印。

## 生成文档

在临时脚本里用 python-docx 构建，写完自行核对：

1. 标题层级：`add_heading(text, level=1..3)`，正文用 `add_paragraph`。
2. 中文排版：为样式设置东亚字体（如 `style.font.name = '宋体'` 后设置 `rPr.rFonts.set(qn('w:eastAsia'), '宋体')`），正文小四/12pt，标题加粗。
3. 表格：用 `add_table(rows, cols, style='Table Grid')`，表头加粗。
4. 输出到明确路径（绝对路径优先），完成后 `print` 段落数、表格数、文件字节数。

## 编辑已有文档

先读取并定位目标（标题文本或表格索引），再改 `doc.paragraphs[i].text` / 单元格 `cell.text`，保留其它内容，改完另存或原位保存，并在输出里列出改动点。

## 验收与失败处置

- 验收：用 python-docx 重新打开生成文件，确认段落数 > 0、表格数符合预期、文件大小 > 0，并把绝对路径贴给用户。
- 任何脚本报错：输出最前面放「错误行 + 可能原因 + 一条修复命令」，不要只贴堆栈。
