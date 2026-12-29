---
name: xlsx
description: 创建、读取、分析、编辑 Excel（.xlsx/.csv）表格：汇总、筛选、公式、图表、格式设置。处理工作表读写与数据分析请求时使用。
tags: office, xlsx, excel
allowed_tools: read, write, edit, bash
---
# 表格（.xlsx / .csv）

## 第 1 步：依赖检查

- `.csv` 可直接用 Python 标准库 `csv` 处理。
- `.xlsx` 先运行 `bash`：`python -c "import openpyxl; print(openpyxl.__version__)"`；失败时回复第一条写：
  `缺少 openpyxl，请先运行: python -m pip install openpyxl`

依赖缺失时停止生成，不要输出假 xlsx。

## 读取与分析

1. `load_workbook(path, data_only=True)` 读取值；列出工作表名、每表 `max_row/max_column`。
2. 先抽样看前 5 行，确认表头行与列含义，再做计算。
3. 大表先在 Python 里聚合，只把结论与少量明细回给用户，不整表打印。
4. 改公式/格式时用 `data_only=False` 重新打开。

## 生成工作簿

1. 新建 `Workbook()`，首行写表头并加粗，冻结首行（`freeze_panes = "A2"`）。
2. 数字保持数值类型，百分比/日期设置 `number_format`；按内容设置列宽（上限约 40）。
3. 需要图表时使用 `openpyxl.chart`（BarChart/LineChart/PieChart），设置分类轴与数值引用。
4. 保存到明确路径，`print` 工作表数与行列数。

## 编辑已有工作簿

复制原文件到目标路径后再改（避免破坏源文件），只动目标单元格/工作表，输出改动清单（表名、单元格、旧值 → 新值）。

## 验收与失败处置

- 验收：重新打开生成文件，核对 sheet 名、行列数、文件大小 > 0，给出绝对路径。
- 失败：把「错误原因 + 一条修复命令」放在输出最前面；文件被占用（PermissionError）时提示关闭 Excel 后重试。
