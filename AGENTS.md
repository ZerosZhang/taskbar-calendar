# 任务栏日历

任务栏时钟点击弹出时光序事项面板的 WPF 应用（net10.0-windows）。

## 构建

```bash
dotnet build TaskbarCalendar/TaskbarCalendar.csproj
```

解决方案文件 `TaskbarCalendar.slnx` 在当前 SDK 下会报 MSB4025，直接构建 csproj。

## 发布与部署

用户说「发布」或「重新发布」时，执行以下两步：

```bash
pwsh -NoProfile -File publish.ps1
cp Publish/TaskbarCalendar.exe "/d/Installation/任务栏日历/TaskbarCalendar.exe"
```

- `publish.ps1` 会清空 `Publish` 目录，再生成自包含 win-x64 单文件 `Publish/TaskbarCalendar.exe`。
- 部署目录 `D:\Installation\任务栏日历` 里的 `data` 是运行数据（`settings.json`、`tasks.db`、`app.log`），只覆盖 exe，不要动 `data`。
- 复制前确认程序未运行（`tasklist | grep -i TaskbarCalendar`）。

## 复习备忘

- 文档来源：扫描 Obsidian 仓库（`settings.json` 里的 `ReviewVaultPath`）中 frontmatter `tags`/`tag` 命中 `ReviewTag`（默认「复习」）的 `.md`，每篇一条知识点，唯一键是文件名。实现在 `Services/ReviewVaultScanner.cs`，不依赖 Obsidian CLI。
- 时间序同步：`Services/ReviewSyncService.cs`，艾宾浩斯曲线每天一次；面板「刷新」按钮会先重扫仓库再同步（`SyncNowAsync(_rescan_review: true)`）。
- 旧方案 `复习.md` 的解析代码（`ReviewMarkdownParser.Parse`）保留，当前入口用的是 `ParseDocument`。
