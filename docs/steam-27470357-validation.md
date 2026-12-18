# Steam build 27470357 兼容性验证（2026-12-18）

验证日期：2026-12-18。目标为 Steam app `2333000`、depot `2333001`、manifest `4031031075994925597`，Unity `6000.3.15f1`（`6000.3.15.12692100`）、IL2CPP metadata v39。

| 文件 | SHA256 |
| --- | --- |
| GameAssembly.dll | `fa1e3a3247bbccfa31b828d475f1b6eb7d05306939a7f6c831f2975c7fd7bacf` |
| global-metadata.dat | `746864119c2685ded1eb789afc7edc0e7fbc5248f1be00fe392434f734ec9ef9` |

## CE 修改表（`SilverPines.CT`）

使用 Il2CppDumper 导出到 `_dump/new_20261218/` 并运行 [build_symbols.py](../scripts/build_symbols.py) 与 [aobcheck.py](../scripts/aobcheck.py)（清单见 [patterns.json](../scripts/patterns.json)）：

- 7 项原有特征码均在可执行区唯一命中（RVA 随编译位置移动）：`GDC_TI`、`GR_TI`、`CH_TI`、`OHK`、`DUR1`、`POWER`、`MONEY`。
- `PlayerMainInventory.ApplyDurabilityLossToEquippedItem`（`DUR2`）不再内联 `MeleeWeaponItemInstance.RemoveDurability`，改为直接调用后者（`0x6DE81C -> 0x6F9D80`），原内联 `subss` 特征码失效（0 命中）。
- `SilverPines.CT` 中 `SP_DUR2` 改为 `scanAny`，优先匹配新版的调用点特征（并校验调用目标包裹 `SP_DUR1`），保留旧版内联特征作为回退；仅在旧版命中时注册并修补 `SP_DUR2`，新版下直接由 `SP_DUR1` 覆盖所有近战耐久扣除路径。
- `aobcheck.py` 新增可选 `call_ref` 校验，`patterns.json` 中 8 项全部通过（`ALL OK`）。

| 定位项 | 新版特征起点 RVA | 所属方法 | 状态 |
| --- | --- | --- | --- |
| `GDC_TI` | `0x881E70` | `CharacterStamina$$ConsumeStamina` | 通过（仅移动） |
| `GR_TI` | `0x8379F8` | `GlobalReferences$$get_Instance` | 通过（仅移动） |
| `CH_TI` | `0x7C2B52` | `CharacterHealth$$ApplyDamageInstance` | 通过（仅移动） |
| `OHK` | `0x7C29EB` | `CharacterHealth$$ApplyDamageInstance` | 通过（仅移动，非玩家分支 `0x7C2A45`） |
| `DUR1` | `0x6F9DAF` | `MeleeWeaponItemInstance$$RemoveDurability` | 通过（仅移动，`subss` @ `0x6F9DB4`） |
| `DUR2` | `0x6DE807` | `PlayerMainInventory$$ApplyDurabilityLossToEquippedItem` | 新特征替换原内联（`call RemoveDurability` @ `0x6DE81C`） |
| `POWER` | `0x7CB3E2` | `CharacterInventory$$Update` | 通过（仅移动，`subss` @ `0x7CB3E7`） |
| `MONEY` | `0x6E4AA7` | `PlayerMainInventory$$RemoveMoney` | 通过（仅移动，`sub` @ `0x6E4AAB`） |

下列 14 个依赖字段名称、类型、静态/实例属性和偏移均与前版一致（十六进制）：

| 类型 | 已核对字段及偏移 |
| --- | --- |
| `GameDebugCommands` | `CHEAT_INFINITE_AMMO +02`、`CHEAT_INFINITE_STAMINA +03`、`CHEAT_INVINCIBLE +04`、`CHEAT_MASTER_KEY +05`、`CHEAT_MAP_SHOW_EVERYTHING +06`、`ALWAYS_WEAKPOINT_HIT +08` |
| `CharacterHealth` | `JESUS_PLAYER +00`、`m_minimumHealth +A8`、`m_currentHealth +AC`、`m_blockedBySaveLoad +B0` |
| `GlobalReferences` | `m_instance +00`、`MainInventory +50` |
| `PlayerMainInventory` | `m_money +100` |
| `MeleeWeaponItemInstance` | `m_currentDurability +60` |

一击必杀注入点仍在 `GameUtils.IsPlayer` 返回后，非玩家跳转目标 `SP_OHK_NP` 为 `0x7C2A45`，返回指令位置为 `0x7C29F6`；`CharacterHealth.set_Health`（`0x7C3A20`）仍按 `[m_minimumHealth, MaxHealth]` 限幅。

## 大笑附加插件（`laughaddon/`、`FrogLaugh.dll` 1.0.0）

- 使用 `sp-compat` 对新版 `GameAssembly.dll` + `global-metadata.dat` 进行离线元数据校验：19 个游戏程序集引用 + 8 项显式 Unity/PlayMaker 成员检查全部通过（`27 references ok, 0 missing`）。
- 游戏目录中的 `BepInEx/interop` 仍为旧版 build 26489514 时生成（`assembly-hash.txt` 为 `ecbc60e07994590035f3855068eaa46b`，时间戳 `2026-11-08`），需在用户首次启动新版游戏时由 BepInEx 自动重建；插件源码及引用的成员签名未变化，无需修改或重编 `FrogLaugh.dll`，版本保持 `1.0.0`。

以上均为离线文件、反编译元数据和指令核验；新版尚未启动游戏进行实机验证。
