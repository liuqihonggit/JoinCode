---
name: pdf
description: 读取、提取、总结 PDF 文档：按页查看内容、定位章节、转录表格或摘要。用户给 .pdf 文件要求阅读或总结时使用。
tags: office, pdf, reading
allowed_tools: read, write, edit, bash
---
# PDF 读取

## 首选路径：jcc 的 read 工具

1. 先用 `read` 读 `.pdf`（会按页渲染），一次最多读取有限页；页数多时用 `pages` 参数分批，如 `pages: "1-5"`。
2. 需要定位时先读前 1~2 页（封面/目录），再按目录页数跳读。
3. 大文档分段读完再汇总，不要只凭第一页下结论。

## 文本提取（需要全文检索/精确引文时）

先做依赖检查，任一可用即可：

- `python -c "import pdfplumber; print(pdfplumber.__version__)"`
- 或 `python -c "import pypdf; print(pypdf.__version__)"`

都缺失时不要静默放弃：回复第一条给出安装命令（`python -m pip install pdfplumber`），同时先用 read 工具能读的页继续完成任务。

## 输出要求

- 摘要先给结论（3~5 条），再给分章节要点；引文标注页码。
- 表格识别不确定时注明「第 N 页表格按图像读取，数值待核对」，不要编造。
- 扫描件（无文本层）说明「按页面图像识别」，不要把识别不准归因于文件损坏。

## 失败处置

- 文件不存在：提示实际查找过的路径并列出同目录下的 .pdf 文件。
- 损坏/加密：说明是哪种（无法打开 / 需要密码），给出下一步（重新导出或提供密码）。
