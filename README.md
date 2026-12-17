# RimWorld Mods

这里收录独立安装的小型模组和兼容补丁。每个目录对应一个模组，存档仍使用原来的 packageId。

| 模组 | 用途 | 构建参考版本 |
| --- | --- | --- |
| [CE CIWS Targeting Fix](mods/CE_CIWS_TargetingFix) | 修复 Combat Extended 近防炮的目标锁定和拦截判定 | 1.6 |
| [统一储物交互](mods/UnifiedStorageInteraction) | 合并多格储物建筑的右键菜单，支持 CE 批量拾取 | 1.7 |
| [一键避难](mods/SimpleShelter) | 右键指定安全区，左键切换避难状态 | 1.7 |
| [科研搜索修复](mods/LocalResearchSearch) | 为 Research Tab Optimizer 复用搜索索引，兼容拼音搜索 | 1.7 |
| [狩猎纪念碑](mods/HuntingTrophies) | 按物种或异种累计击杀，在里程碑获得雕像 | 1.7 |

CIWS 原有元数据也列出 1.7。当前构建使用公开的 CE 16.7.4.0，未验证 1.7 本地移植版。表格中的版本指编译引用。

## 构建

安装 .NET 10 SDK 和 PowerShell 7，在仓库根目录执行 `./Tools/Build.ps1 -Mod SimpleShelter`。省略 `-Mod` 构建全部项目。将 `artifacts/SimpleShelter/SimpleShelter.zip` 解压到游戏的 Mods 目录即可。

需要 CE 的项目自动下载并校验上游发布包。也可用环境变量 `CombatExtendedAssemblyPath` 指定本机 DLL 的绝对路径。

## 新增与发布

在 `mods/<名称>` 下放置 About、资源和 `Source/<名称>.csproj`。目录名与程序集名保持一致。公共引用由根目录的 Directory.Build 文件提供。

Actions 支持按目录名手动构建。推送形如 `SimpleShelter/v1.0.0` 的标签会为该模组创建独立的 GitHub Release。工坊上传尚未启用。
