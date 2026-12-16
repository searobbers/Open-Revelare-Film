# Open-Revelare-Film 发布清单

应用只检查 [searobbers/Open-Revelare-Film 的 GitHub Releases](https://github.com/searobbers/Open-Revelare-Film/releases)。普通标签、草稿、预发布版和上游的 `v*` 标签不会触发更新。保留从上游继承的历史标签。

## 版本准备

1. 对齐 GUI 项目的 `<Version>`、Windows 安装脚本的 `MyAppVersion`、首页、手册和更新日志。版本号采用 `1.1.0` 这样的格式。
2. 在 [CHANGELOG.md](CHANGELOG.md) 顶部写入形如 `## film-v1.1.0（2026-12-16）` 的标题。工作流取该标题到下一个二级标题之间的内容作为发布说明。
3. 按[构建说明](README.zh-CN.md#从源码构建)准备原生依赖，运行 `dotnet test -c Release`。确认提交已进入本仓库的 main，并核对推送目标。

## 构建与审核

先确认本仓库已启用 GitHub Actions。手动运行 [release 工作流](.github/workflows/release.yml) 可预检构建。下列命令以 1.1.0 为例，每个新版本只打一次标签。

```bash
repo=https://github.com/searobbers/Open-Revelare-Film.git
git tag -a film-v1.1.0 -m 'Open-Revelare-Film 1.1.0'
git push "$repo" refs/tags/film-v1.1.0
```

推送标签触发构建，完成后生成 GitHub Release 草稿。核对说明与安装包，测试安装、打开旧工程、导出和检查更新。macOS 的临时签名包未经 Apple 公证，需在发布说明中注明。

| 平台 | 1.1.0 的文件名 |
| --- | --- |
| macOS Apple Silicon | `Open-Revelare-Film-1.1.0-arm64.dmg` |
| macOS Intel | `Open-Revelare-Film-1.1.0-x86_64.dmg` |
| Windows x64 | `Open-Revelare-Film-1.1.0-setup.exe` |
| Linux x86_64 | `Open-Revelare-Film-1.1.0-x86_64.AppImage` |

## 正式发布后

手动发布正式版后，从旧版 Film 的「帮助 → 检查更新」验证提示和下载链接。再用当前版本确认不会重复提示。若对应安装包缺失，[更新器](src/OpenRevelare.Gui/Services/Updater.cs) 会打开本仓库该版本的详情页。网络失败时手动检查会报告失败，启动时静默跳过。
