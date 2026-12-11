; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
JCC4020 | PartCatalog | Error | 节点零件所属消费点未在 root.yaml 登记
JCC4021 | PartCatalog | Error | 零件 ID 重复
JCC4022 | PartCatalog | Error | 零件 ID 为空
JCC4023 | PartCatalog | Error | 参数化工厂不满足 INodeFactory 契约
JCC4026 | PartCatalog | Error | 节点绑定条目缺少 type/factory
JCC4027 | PartCatalog | Error | 节点绑定键重复
JCC4028 | PartCatalog | Error | 绑定键的消费点未在 root.yaml 登记
JCC4038 | PartCatalog | Error | 管道装配计划不完整
JCC4039 | PartCatalog | Error | 管道步骤缺少 new/resolve
JCC4040 | CapabilityNodes | Error | 能力 id 重复
JCC4041 | CapabilityNodes | Error | 能力条目缺少 id
