# D-ToT 数据目录（规则、文案、词表）

> 节点行为由 `handler` 关联 `DToTNodeHandlers` 注册表；文案与词表只被读取，改这里不需要改 C#。
> 本文件由 `non_deliverables_tools/scripts/Sync-CatalogDocs.py` 生成，CI 会校验是否过期。

<!-- BEGIN GENERATED: dtot -->
## 节点（state_machine.yml）

| id | kind | handler | inputs | outputs | 转移目标 |
|---|---|---|---|---|---|
| `dtot.receive` | deterministic | `receive` | - | task_description, task_signal | dtot.check.history / __pass__ |
| `dtot.check.history` | deterministic | `check_history` | task_description | history_hits, history_evidence, history_sources, is_new_task | dtot.verify.completion / dtot.echo |
| `dtot.verify.completion` | deterministic | `verify_completion` | task_description, history_evidence | completion_verdict, completion_evidence | dtot.clarify.intent / dtot.echo |
| `dtot.clarify.intent` | user_interaction | `clarify` | task_description, history_evidence, completion_verdict | intent_kind, intent_reason, parse_ok | dtot.echo / dtot.verify.defect / dtot.clarify.fallback |
| `dtot.verify.defect` | deterministic | `verify_defect` | intent_answer, task_description | defect_hits, defect_evidence | dtot.echo |
| `dtot.clarify.fallback` | user_interaction | `clarify_retry` | task_description | intent_kind | dtot.echo |
| `dtot.echo` | deterministic | `echo` | history_evidence, completion_verdict, intent_kind | echo_checklist, info_sufficient | dtot.dispatch / dtot.check.history |
| `dtot.dispatch` | deterministic | `dispatch` | is_new_task, intent_kind, echo_checklist | - | __pass__ / __short_circuit_echo__ / __pass__ |

## 文案块（texts.yml）

共 33 块：

- `supplement_prefix`
- `history_evidence_empty`
- `history_evidence_line`
- `history_evidence_refs`
- `clarify_retry_prefix`
- `clarify_evidence_footer`
- `clarify_unknown_answer`
- `clarify_turns_exhausted`
- `checklist_history`
- `checklist_history_hit`
- `checklist_history_miss`
- `checklist_evidence`
- `checklist_completion`
- `checklist_intent`
- `checklist_defect`
- `echo_header`
- `echo_reason`
- `echo_footer`
- `probe_completion_no_keywords`
- `probe_completion_git`
- `probe_completion_no_dirs`
- `probe_completion_scan`
- `probe_defect_no_keywords`
- `probe_defect_git`
- `probe_defect_scan`
- `direction_change_missing_root_cause`
- `direction_change_missing_obstacle`
- `direction_change_missing_new_direction`
- `direction_change_missing_evidence_refs`
- `direction_change_missing_blocking_evidence`
- `direction_change_limit_exceeded`
- `direction_change_limit_log`
- `direction_change_not_authorized`

## 词表（keywords.yml）

- 任务动词 29 个，代码标记 10 个，通用词 40 个
- 意图序号：1→purpose、2→defect、3→requirement_change
- 意图关键词优先级：`requirement_change` → `defect` → `purpose`

## 换向门策略（policy.yml）

| 键 | 值 |
|---|---|
| `id` | dtot-policy |
| `version` | 1 |
| `direction_change.max_changes` | 3 |
| `direction_change.require_root_cause` | true |
<!-- END GENERATED: dtot -->
