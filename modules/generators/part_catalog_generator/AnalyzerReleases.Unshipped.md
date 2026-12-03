; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
JCC4020 | PartCatalog | Error | 节点零件所属消费点未在 root.yaml 登记
JCC4021 | PartCatalog | Error | 零件 ID 重复
JCC4022 | PartCatalog | Error | 零件 ID 为空
JCC4023 | PartCatalog | Error | 参数化工厂不满足 INodeFactory 契约
