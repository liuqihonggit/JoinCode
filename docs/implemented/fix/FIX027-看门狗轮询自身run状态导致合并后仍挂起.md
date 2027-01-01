# FIX027. 看门狗轮询自身 run 状态导致合并后仍挂起到 60 分钟超时

- 状态：completed
- 日期：2027-01-02
- 关联：`.github/workflows/ci.yml`、PR #1236、PR #1235

## 现象

PR #1236 已于 2027-01-01T18:28:38Z 合并（squash commit `62cffe938`），其余 21 项检查全部通过，但该 PR 触发的 CI run `53179876025` 仍为 `in_progress`，唯一未结束的 job 是 `164680918172 fail-fast watchdog`，直到 60 分钟轮询上限耗尽前都不会自行退出。

```
PR #1236: state=MERGED, mergedAt=2027-01-01T18:28:38Z, mergeCommit=62cffe938aad75e8c3e1a82992d57c1fe43f38ed
run 53179876025: status=in_progress, conclusion=null, updated_at=2027-01-01T18:28:33Z
jcc gh run view 53179876025:
  Status: in_progress
  ⊘ 取消 Job (1 个):
    ⊘ 164680918172 fail-fast watchdog
```

PR 合并后 run 不会自动终止，看门狗继续占用 runner；本次已通过 GitHub cancel API 手动取消该 run：

```
$ jcc gh api repos/liuqihonggit/JoinCode/actions/runs/53179876025/cancel --method POST
$ jcc gh api repos/liuqihonggit/JoinCode/actions/runs/53179876025 --jq '.status, .conclusion'
completed
cancelled
```

## 根因

`fail-fast-watchdog` 是 run 内的一个普通 job，源码用 `repos/$REPO/actions/runs/$RUN_ID` 的 `.status` 判断是否退出，只有 `.status != "in_progress"` 才退出。但 GitHub Actions 的 run 只有在其所有 job（包括 `fail-fast-watchdog` 自身）都完成后才会变为 `completed`：看门狗等 run 结束 → run 等其他 job 和看门狗结束 → 自锁，只能等 120 轮（60 分钟）轮询耗尽或被手动取消。原注释「run 正常结束（全部 job 出结论）则退出」与实现不符。

## 修复

- `.github/workflows/ci.yml`：改为按 jobs 列表判断——
  - 保留快速门禁失败即调用 run cancel API 的逻辑；
  - 每轮读取 `actions/runs/$RUN_ID/jobs?per_page=100`，排除 `fail-fast watchdog` 自身；只要至少存在一个其他 job 且其余 job 全部 `status == "completed"`，立即正常退出；
  - 仅在 `run.status == "completed"` 时才用 run 状态直接退出，不再把 `in_progress` 当成需要继续等待的唯一依据。

## 验收（真实输出）

- YAML 解析：

```
$ python -c "import yaml; yaml.safe_load(open('.github/workflows/ci.yml', encoding='utf-8')); print('ci.yml YAML OK')"
ci.yml YAML OK
```

- 行为验收（PR #1238，CI run `53181762630`）：其余 22 个 job 全部通过后，看门狗在下一轮 30 秒轮询自行退出，整轮 run 以 `success` 在 4m19s 收尾（旧实现会自锁到 60 分钟超时）：

```
$ jcc gh run view 53181762630
Status: completed  Conclusion: success
ID: 53181762630  Elapsed: 4m19s

$ jcc gh pr checks 1238 --refresh --all
汇总: 22 通过, 0 失败, 0 警告, 0 进行中, 1 跳过(依赖链跳过,非失败)
fail-fast watchdog	pass

$ jcc gh run view 53181762630 --job_id 164686859968 --log --filter "看门狗退出"
62	其余 22 个 job 已全部出结论，看门狗退出
```
