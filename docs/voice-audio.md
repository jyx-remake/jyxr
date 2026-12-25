# 语音包制作与混音

## 先给一句对白配音

把录音放进启用的 MOD 的 `assets/audio/voice/nanxian/wake.ogg`，在该 MOD 的 `data/voices.json` 中写入下面的映射。新做的 addon 需要遵循 [MOD 清单约定](mod-data-patching.md)。无需改动基础剧情。

```json
{
  "dialogue": {
    "dlg_f1244035e1205bf204e6d5f91dc8fe65": "audio/voice/nanxian/wake"
  }
}
```

这个 ID 对应「南贤：年轻人，你醒了。」。基础包的「新手村_南贤开场」与「original_主角之家.开场2」共用它。重启游戏后进入对应剧情即可试听。文件引用与其他外部音频一样由 AssetResolver 解析，可用资源 ID 或 audio/ 路径。使用非循环的单句录音。

## 批量准备 AI 配音

在仓库根执行，主 MOD 放在第一位，后面列出 addon 及其依赖目录。VoiceSheet 使用各目录的 `mod.json` 标识和启动器依赖顺序。工具加载实际内容并遍历生效段中的分支、战斗结果、选项提示和选项下的对白。工具只读取本地素材，不连接配音服务。

```sh
dotnet build tools/VoiceSheet
dotnet run --no-build --project tools/VoiceSheet -- mods/jyxr-base > lines.jsonl
```

每行一个 JSON 对象，按 ID 排序。相同 ID 合并，若同一个显式 ID 绑定不同说话人或正文，导出会报错。选项按钮文本、命令生成的文本及战场气泡不在剧情清单内。

| 字段 | 制作时的用途 |
| --- | --- |
| id | 与 dialogue 中的键对应 |
| speaker、profile | 原始说话人和 speakers 映射后的声线名，未配置时使用原始说话人 |
| text、spoken | 原始正文和去掉常用富文本标签的朗读草稿 |
| review | 检出形如 `$MALE$` 的动态变量，需人工确定称呼或数字 |
| segments | 使用该录音的剧情段，可据此选择情绪 |
| positions | 与 segments 一一对应，记录该段遍历时从 1 开始的非空台词序号 |
| audio | 已配置的音频引用，未配置时为 null，不表示文件一定存在 |

自动 ID 取说话人、一个零字节和正文拼接后的 UTF-8 数据，计算 SHA-256，取前 16 字节的小写十六进制并加 `dlg_`。计算在变量替换前完成。挪动台词或插行不影响 ID，修改原文、说话人或富文本会改变 ID。同一句需要不同表演，或改稿仍需保留 ID 时，在[对白开头指定 voice](story-authoring.md)。显式 ID 改稿后记得重录。

批量制作时按 profile 选取声线，复核 spoken，把录音放进 assets/audio 下。将已完成的 id 与路径写入 dialogue。后续按 id、朗读稿、声线和制作参数比对增量。运行期只加载命中的录音，缺配音时保留文字。

## 战斗语音

```json
{
  "speakers": { "乔峰": "豪迈" },
  "profiles": {
    "豪迈": {
      "attack": ["audio/voice/qiao/ha1", "audio/voice/qiao/ha2"],
      "hurt": ["audio/voice/qiao/hurt"],
      "defeat": ["audio/voice/qiao/down"],
      "legend": ["audio/voice/qiao/legend"],
      "skill:降龙十八掌": ["audio/voice/qiao/long"],
      "skill:降龙十八掌.震惊百里-降龙十八掌": ["audio/voice/qiao/zhen"],
      "speech:看招！": ["audio/voice/qiao/look"]
    }
  }
}
```

- 每个包都可只提供部分映射。后加载的包覆盖同名 dialogue、speakers 项及同一 profile 内的同名触发项。一个触发项的数组整体替换，候选不能空。speakers 引用的 profile 必须存在。
- 战斗通过角色定义 ID 查 speakers，未映射时直接使用定义 ID 查 profiles。每个触发项先查人物声线，再查 `@male` 或 `@female`。其他性别不套用这两组普通喊声。
- 使用实际技能 ID 查 skill，再查基础技能 ID。奥义缺少报招时查 legend，再用 game-config 的原有奥义人声池，动物不使用原有男女喊声。普通攻击没有报招时才有概率播放 attack。纯恢复动作不触发通用出招喊声。speech 按气泡最终文本匹配，包括标点。技能 audio 仍负责命中音效。
- 在 `data/game-config.json` 的 battleVoice 中调节 attackChance、hurtChance（默认 0.25、0.35）和 globalCooldownMs、actorCooldownMs、skillCooldownMs（默认 1200、3000、8000 毫秒）。实际时间不受战斗加速影响。奥义与战败可跳过冷却。
- 一次只播一条人声。优先级从高到低为剧情、奥义、战败、报招、气泡、通用出招、受击。同级或低级请求丢弃，不排队。已成功播放才计冷却，多个候选时尽量避免连续重复。

## 宿主行为与试听检查

Bgm 和 SFX 汇入 Backing，Voice 独立输出。设置页分别控制三路音量和开关。语音开始时 Backing 在 80 毫秒内降低 5 dB，结束后在 280 毫秒内恢复。音乐切换用两个播放器交叉淡化 450 毫秒，音效保留 12 路复音。所有玩家设置独立于存档。

1. 进入已配音的对白。点按补全逐字显示、同一句翻页，确认语音不中断也不重播。进入下一句、跳过、读档或退出时旧语音应停止。跳过到有配音的必选提示时，即使仍按住 Ctrl，也播放一次该提示。
2. 切换普通招式和奥义，确认报招只播一次，命中音效仍在。群攻、自动战斗和加速时检查冷却和抢占，退出战场后确认没有残留语音。
3. 分别关闭音乐、音效和人声。播放人声时拖动音乐滑块，结束后应保持新音量。切换地图、战斗和视频，确认音乐切换与暂停恢复。
4. 移除测试语音包后重启，确认剧情仍可推进，战斗使用基础包已有的喊声。
