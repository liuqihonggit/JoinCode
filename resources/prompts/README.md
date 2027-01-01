# 提示词目录（yml 是唯一来源）

> 提示词正文与元数据（name/kind/category/description/params）只存在于本目录的 yml。
> C# 侧按 name 调 `PromptResourceLoader.Default.GetContent(name)`，不再有 `[PromptTemplate]` 元数据。
> 本文件由 `non_deliverables_tools/scripts/Sync-CatalogDocs.py` 生成，CI 会校验是否过期。

<!-- BEGIN GENERATED: prompts -->
共 102 个提示词。

| name | kind | category | params | slots | triggers | 文件 |
|---|---|---|---|---|---|---|
| `clarify_intent` | dtot | plan | - | - | - | [dtot/clarify_intent.yml](dtot/clarify_intent.yml) |
| `goal_stagnation_action` | fragment | goal | - | goal_stagnation_alert | - | [fragments/goal/goal_stagnation_action.yml](fragments/goal/goal_stagnation_action.yml) |
| `goal_stagnation_alert` | fragment | goal | objective, formatted_duration, turns_completed, avg_seconds_per_turn | goal_stagnation_alert | - | [fragments/goal/goal_stagnation_alert.yml](fragments/goal/goal_stagnation_alert.yml) |
| `long_task_pump_progress` | fragment | perception | - | long_task_pump | - | [fragments/perception/long_task_pump_progress.yml](fragments/perception/long_task_pump_progress.yml) |
| `long_task_pump_reanchor` | fragment | perception | elapsed | long_task_pump | - | [fragments/perception/long_task_pump_reanchor.yml](fragments/perception/long_task_pump_reanchor.yml) |
| `long_task_pump_stop_gate` | fragment | perception | - | long_task_pump | - | [fragments/perception/long_task_pump_stop_gate.yml](fragments/perception/long_task_pump_stop_gate.yml) |
| `problem_bisection` | fragment | workflow | - | long_task_pump, goal_stagnation_alert | - | [fragments/workflow/problem_bisection.yml](fragments/workflow/problem_bisection.yml) |
| `acceptance_first` | section | rules | - | - | - | [sections/rules/acceptance_first.yml](sections/rules/acceptance_first.yml) |
| `acquisition_loop` | section | rules | - | - | 13 kw | [sections/rules/acquisition_loop.yml](sections/rules/acquisition_loop.yml) |
| `actions` | section | workflow | - | - | - | [sections/workflow/actions.yml](sections/workflow/actions.yml) |
| `additional_workdirs` | section | system | - | - | - | [sections/system/additional_workdirs.yml](sections/system/additional_workdirs.yml) |
| `advisor_tool` | section | tools | - | - | - | [sections/tools/advisor_tool.yml](sections/tools/advisor_tool.yml) |
| `agent_notes` | section | agent | - | - | - | [sections/agent/agent_notes.yml](sections/agent/agent_notes.yml) |
| `agent_tool` | section | agent | agent, subagent_usage_guidance | - | - | [sections/agent/agent_tool.yml](sections/agent/agent_tool.yml) |
| `away_summary` | section | agent | summary | - | - | [sections/agent/away_summary.yml](sections/agent/away_summary.yml) |
| `binary_switch_acceptance` | section | rules | - | - | 12 kw | [sections/rules/binary_switch_acceptance.yml](sections/rules/binary_switch_acceptance.yml) |
| `brief` | section | domain | send_user_message | - | - | [sections/domain/brief.yml](sections/domain/brief.yml) |
| `chrome_automation` | section | domain | tool_search, skill | - | 9 kw | [sections/domain/chrome_automation.yml](sections/domain/chrome_automation.yml) |
| `coding_config` | section | workflow | - | - | 20 kw | [sections/workflow/coding_config.yml](sections/workflow/coding_config.yml) |
| `coding_philosophy` | section | workflow | - | - | - | [sections/workflow/coding_philosophy.yml](sections/workflow/coding_philosophy.yml) |
| `communicating` | section | workflow | - | - | - | [sections/workflow/communicating.yml](sections/workflow/communicating.yml) |
| `companion` | section | agent | name, species | - | - | [sections/agent/companion.yml](sections/agent/companion.yml) |
| `competitive_edge` | section | domain | - | - | 22 kw | [sections/domain/competitive_edge.yml](sections/domain/competitive_edge.yml) |
| `consolidation` | section | memory | - | - | 12 kw | [sections/memory/consolidation.yml](sections/memory/consolidation.yml) |
| `context_compression` | section | memory | - | - | - | [sections/memory/context_compression.yml](sections/memory/context_compression.yml) |
| `coordinator` | section | agent | - | - | - | [sections/agent/coordinator.yml](sections/agent/coordinator.yml) |
| `cyber_risk` | section | domain | - | - | - | [sections/domain/cyber_risk.yml](sections/domain/cyber_risk.yml) |
| `deadlock_audit` | section | domain | - | - | 15 kw | [sections/domain/deadlock_audit.yml](sections/domain/deadlock_audit.yml) |
| `default_agent_prompt` | section | agent | - | - | - | [sections/agent/default_agent_prompt.yml](sections/agent/default_agent_prompt.yml) |
| `description_rules` | section | rules | description | - | - | [sections/rules/description_rules.yml](sections/rules/description_rules.yml) |
| `desktop_ui_workflow` | section | rules | - | - | 38 kw | [sections/rules/desktop_ui_workflow.yml](sections/rules/desktop_ui_workflow.yml) |
| `discover_skills` | section | domain | - | - | - | [sections/domain/discover_skills.yml](sections/domain/discover_skills.yml) |
| `doing_tasks` | section | workflow | - | - | - | [sections/workflow/doing_tasks.yml](sections/workflow/doing_tasks.yml) |
| `environment` | section | system | date, date_utc, date_local, utc_offset, cwd, is_git, platform, encoding, tools | - | - | [sections/system/environment.yml](sections/system/environment.yml) |
| `external_rules` | section | rules | - | - | - | [sections/rules/external_rules.yml](sections/rules/external_rules.yml) |
| `fact_inquiry` | section | system | - | - | 21 kw | [sections/system/fact_inquiry.yml](sections/system/fact_inquiry.yml) |
| `feedback` | section | workflow | issues_explainer, feedback_channel, product_name | - | - | [sections/workflow/feedback.yml](sections/workflow/feedback.yml) |
| `formation` | section | swarm | - | - | - | [sections/swarm/formation.yml](sections/swarm/formation.yml) |
| `git_worktree` | section | domain | - | - | - | [sections/domain/git_worktree.yml](sections/domain/git_worktree.yml) |
| `glob_rules` | section | rules | description | - | - | [sections/rules/glob_rules.yml](sections/rules/glob_rules.yml) |
| `goal_driven` | section | domain | - | - | - | [sections/domain/goal_driven.yml](sections/domain/goal_driven.yml) |
| `governance_portability` | section | rules | - | - | 11 kw | [sections/rules/governance_portability.yml](sections/rules/governance_portability.yml) |
| `hooks` | section | rules | - | - | - | [sections/rules/hooks.yml](sections/rules/hooks.yml) |
| `intent_goal_wish` | section | rules | - | - | 8 kw | [sections/rules/intent_goal_wish.yml](sections/rules/intent_goal_wish.yml) |
| `intro` | section | domain | - | - | - | [sections/domain/intro.yml](sections/domain/intro.yml) |
| `keep_going` | section | system | - | - | 1 kw + regex | [sections/system/keep_going.yml](sections/system/keep_going.yml) |
| `language` | section | system | language | - | - | [sections/system/language.yml](sections/system/language.yml) |
| `memory` | section | memory | memory_content, content, path, max_chars, used_chars, over_budget, truncated_notice, write_tool, archive_tool, topic_dir, lines, bytes, soft_lines, soft_bytes, soft_exceeded, notice | - | - | [sections/memory/memory.yml](sections/memory/memory.yml) |
| `meta_instruction_hiding` | section | rules | - | - | - | [sections/rules/meta_instruction_hiding.yml](sections/rules/meta_instruction_hiding.yml) |
| `model_info` | section | system | model_name, model_id, cutoff | - | - | [sections/system/model_info.yml](sections/system/model_info.yml) |
| `negative` | section | system | - | - | regex | [sections/system/negative.yml](sections/system/negative.yml) |
| `numeric_length` | section | system | - | - | - | [sections/system/numeric_length.yml](sections/system/numeric_length.yml) |
| `output_efficiency` | section | system | - | - | - | [sections/system/output_efficiency.yml](sections/system/output_efficiency.yml) |
| `output_style_explanatory` | section | system | - | - | 12 kw | [sections/system/output_style_explanatory.yml](sections/system/output_style_explanatory.yml) |
| `output_style_learning` | section | system | - | - | 6 kw | [sections/system/output_style_learning.yml](sections/system/output_style_learning.yml) |
| `performance_audit` | section | domain | - | - | 19 kw | [sections/domain/performance_audit.yml](sections/domain/performance_audit.yml) |
| `proactive` | section | workflow | sleep_tool | - | - | [sections/workflow/proactive.yml](sections/workflow/proactive.yml) |
| `project_rules` | section | rules | app_data_folder, rules_folder, project_rules_file, project_rules | - | - | [sections/rules/project_rules.yml](sections/rules/project_rules.yml) |
| `repl_mode` | section | workflow | file_read, file_write, file_edit, glob, grep, bash, agent | - | - | [sections/workflow/repl_mode.yml](sections/workflow/repl_mode.yml) |
| `replacement_methodology` | section | rules | - | - | 9 kw | [sections/rules/replacement_methodology.yml](sections/rules/replacement_methodology.yml) |
| `review_workflow` | section | workflow | - | - | 10 kw + regex | [sections/workflow/review_workflow.yml](sections/workflow/review_workflow.yml) |
| `round_gate` | section | workflow | invocation | - | - | [sections/workflow/round_gate.yml](sections/workflow/round_gate.yml) |
| `scratchpad` | section | memory | path | - | - | [sections/memory/scratchpad.yml](sections/memory/scratchpad.yml) |
| `session_guidance` | section | rules | ask_user, agent, subagent_usage_guidance, skill | - | - | [sections/rules/session_guidance.yml](sections/rules/session_guidance.yml) |
| `shell_info` | section | system | bash, shell_name, display_name, shell_path | - | - | [sections/system/shell_info.yml](sections/system/shell_info.yml) |
| `simple_mode` | section | workflow | cwd, date | - | - | [sections/workflow/simple_mode.yml](sections/workflow/simple_mode.yml) |
| `skill` | section | domain | skill_tool | - | - | [sections/domain/skill.yml](sections/domain/skill.yml) |
| `state_machine_design` | section | workflow | - | - | 11 kw | [sections/workflow/state_machine_design.yml](sections/workflow/state_machine_design.yml) |
| `structured_task_workflow` | section | workflow | - | - | 16 kw | [sections/workflow/structured_task_workflow.yml](sections/workflow/structured_task_workflow.yml) |
| `summarize_tool_results` | section | tools | - | - | - | [sections/tools/summarize_tool_results.yml](sections/tools/summarize_tool_results.yml) |
| `system` | section | system | - | - | - | [sections/system/system.yml](sections/system/system.yml) |
| `system_reminders` | section | system | - | - | - | [sections/system/system_reminders.yml](sections/system/system_reminders.yml) |
| `teammate_communication` | section | agent | agent_send_message | - | - | [sections/agent/teammate_communication.yml](sections/agent/teammate_communication.yml) |
| `todo_task` | section | workflow | tool_name | - | - | [sections/workflow/todo_task.yml](sections/workflow/todo_task.yml) |
| `token_budget` | section | workflow | - | - | - | [sections/workflow/token_budget.yml](sections/workflow/token_budget.yml) |
| `tone` | section | system | - | - | - | [sections/system/tone.yml](sections/system/tone.yml) |
| `tool_result_clearing` | section | tools | - | - | - | [sections/tools/tool_result_clearing.yml](sections/tools/tool_result_clearing.yml) |
| `tools` | section | tools | file_read, file_edit, file_write, count, group_count, visible_count, tool_count, isolated_count | - | - | [sections/tools/tools.yml](sections/tools/tools.yml) |
| `user_delegation` | section | system | - | - | 18 kw | [sections/system/user_delegation.yml](sections/system/user_delegation.yml) |
| `verification` | section | rules | - | - | - | [sections/rules/verification.yml](sections/rules/verification.yml) |
| `version_info` | section | system | version, build_time | - | - | [sections/system/version_info.yml](sections/system/version_info.yml) |
| `baseline_survey` | template | system | domain, problem, csharp_path, baseline_path, original_spec, return_line_limit | - | - | [templates/system/baseline_survey.yml](templates/system/baseline_survey.yml) |
| `code_analysis` | template | skill | - | - | - | [templates/skill/code_analysis.yml](templates/skill/code_analysis.yml) |
| `code_generation` | template | skill | - | - | - | [templates/skill/code_generation.yml](templates/skill/code_generation.yml) |
| `compact` | template | memory | file_read_tool, bash_tool, grep_tool, glob_tool, file_edit_tool, file_write_tool, detailed_analysis, custom_instructions, formatted_summary, transcript_path | - | - | [templates/memory/compact.yml](templates/memory/compact.yml) |
| `context_handoff` | template | memory | - | - | - | [templates/memory/context_handoff.yml](templates/memory/context_handoff.yml) |
| `continuation` | template | goal | objective, constraints, budget_lines, evaluator_reason, elapsed_seconds, tokens_used, token_budget, turns_completed, avg_seconds_per_turn, formatted_duration, goal_id, verification, round_number, stagnation_alert, swarm_id, batch, node_id, variant, scope_items, acceptance_items, out_of_scope, allowed_paths, forbidden_paths, project, docs, previous_attempt, verification_deliveries | - | - | [templates/goal/continuation.yml](templates/goal/continuation.yml) |
| `dream_consolidation` | template | dream | memory_root, dir_exists_guidance, transcript_dir, entrypoint_name, max_entrypoint_lines, extra, meta_current_memory, meta_current_chars, meta_max_chars, session_count, session_excerpts | - | - | [templates/dream/dream_consolidation.yml](templates/dream/dream_consolidation.yml) |
| `extract_memories` | template | memory | opener, auto_only_intro, combined_intro, types_section, what_not_to_save, combined_extra_rule, how_to_save, new_message_count, existing_memories, existing_manifest, file_read_tool, file_edit_tool, file_write_tool, grep_tool, glob_tool, bash_tool, agent_tool, frontmatter_example, meta_current_content, meta_current_chars, meta_max_chars, meta_write_tool, topic_new_message_count, topic_index_path, topic_dir, topic_index_content, topic_index_chars, topic_max_chars, topic_manifest, topic_write_tool, topic_archive_tool | - | - | [templates/memory/extract_memories.yml](templates/memory/extract_memories.yml) |
| `magic_docs` | template | memory | doc_path, doc_contents, doc_title, file_edit_tool, custom_instructions_section, custom_instructions | - | - | [templates/memory/magic_docs.yml](templates/memory/magic_docs.yml) |
| `mcp_analyze_bugs` | template | mcp | - | - | - | [mcp/mcp_analyze_bugs.yml](mcp/mcp_analyze_bugs.yml) |
| `mcp_analyze_code` | template | mcp | analysis_type, analysis_prompt, code | - | - | [mcp/mcp_analyze_code.yml](mcp/mcp_analyze_code.yml) |
| `mcp_analyze_general` | template | mcp | - | - | - | [mcp/mcp_analyze_general.yml](mcp/mcp_analyze_general.yml) |
| `mcp_analyze_optimize` | template | mcp | - | - | - | [mcp/mcp_analyze_optimize.yml](mcp/mcp_analyze_optimize.yml) |
| `mcp_analyze_security` | template | mcp | - | - | - | [mcp/mcp_analyze_security.yml](mcp/mcp_analyze_security.yml) |
| `mcp_chat` | template | mcp | message | - | - | [mcp/mcp_chat.yml](mcp/mcp_chat.yml) |
| `mcp_generate_code` | template | mcp | requirement | - | - | [mcp/mcp_generate_code.yml](mcp/mcp_generate_code.yml) |
| `mcp_plan_create_execute` | template | mcp | task | - | - | [mcp/mcp_plan_create_execute.yml](mcp/mcp_plan_create_execute.yml) |
| `mcp_workflow_execute` | template | mcp | task | - | - | [mcp/mcp_workflow_execute.yml](mcp/mcp_workflow_execute.yml) |
| `plan_execution` | template | plan | tool_categories | - | - | [templates/plan/plan_execution.yml](templates/plan/plan_execution.yml) |
| `prompt_suggestion` | template | system | - | - | - | [templates/system/prompt_suggestion.yml](templates/system/prompt_suggestion.yml) |
| `session_memory` | template | memory | notes_path, current_notes, file_edit_tool, max_section_length | - | - | [templates/memory/session_memory.yml](templates/memory/session_memory.yml) |

## Bot×Model 首次提示词（11 个，DSG069）

> 独立目录 `bots/`：一 bot 一 YAML，`default` + `models` 字典覆盖；回退链 bot+model → bot default → global model → global default。

| bot | description | models 覆盖 | 文件 |
|---|---|---|---|
| `_default` | 全局通用兜底首次提示词 | - | [bots/_default.yml](bots/_default.yml) |
| `claude_code_guide` | 使用指南执行子代理 | - | [bots/claude_code_guide.yml](bots/claude_code_guide.yml) |
| `code` | 代码执行子代理 | - | [bots/code.yml](bots/code.yml) |
| `context_compression` | 上下文压缩执行子代理 | - | [bots/context_compression.yml](bots/context_compression.yml) |
| `coordinator` | 协调者子代理 | - | [bots/coordinator.yml](bots/coordinator.yml) |
| `doctor` | 环境诊断执行子代理 | - | [bots/doctor.yml](bots/doctor.yml) |
| `explore` | 探索执行子代理 | - | [bots/explore.yml](bots/explore.yml) |
| `plan` | 规划执行子代理 | - | [bots/plan.yml](bots/plan.yml) |
| `search` | 搜索执行子代理 | - | [bots/search.yml](bots/search.yml) |
| `teammate` | 队友执行子代理 | - | [bots/teammate.yml](bots/teammate.yml) |
| `verification` | 验证执行子代理 | - | [bots/verification.yml](bots/verification.yml) |
<!-- END GENERATED: prompts -->
