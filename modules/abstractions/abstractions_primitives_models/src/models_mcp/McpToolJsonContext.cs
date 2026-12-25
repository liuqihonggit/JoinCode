namespace JoinCode.Abstractions.Models;

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, PropertyNameCaseInsensitive = true, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(StepEvidence.StepEvidenceInput))]
[JsonSerializable(typeof(List<StepEvidence.StepEvidenceInput>))]
[JsonSerializable(typeof(Todo.TodoItemInput))]
[JsonSerializable(typeof(List<Todo.TodoItemInput>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(SwarmNodeInput))]
[JsonSerializable(typeof(List<SwarmNodeInput>))]
[JsonSerializable(typeof(SwarmSpecInput))]
[JsonSerializable(typeof(List<SwarmSpecInput>))]
public partial class McpToolJsonContext : JsonSerializerContext;