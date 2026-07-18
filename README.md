# KGLite

酷狗 Lite 模式音乐播放器，基于 .NET Framework 4.8 + WPF（C# 7.3）。

本项目采用**全云端编译**：本地无需安装 Visual Studio 或 MSBuild，提交代码后由 GitHub Actions 构建，产物下载到 `publish/` 目录。

## 技术栈

| 项目 | 说明 |
|------|------|
| 运行时 | .NET Framework 4.8 |
| UI | WPF |
| 语言 | C# 7.3 |
| 音频 | NAudio |
| JSON | Newtonsoft.Json |
| 单文件打包 | Fody + Costura.Fody（将依赖 DLL 嵌入 exe） |
| 发布平台 | **x64 Release** |

## 目录结构

```
KGLite/                 # 解决方案根目录
├── KGLite/             # WPF 主项目（唯一参与编译的工程）
├── KGLite.sln          # 解决方案
├── icon.ico            # 应用图标
├── build.bat           # 云端编译入口（提交 + 等待 CI + 下载产物）
├── publish/            # CI 产物输出目录（git 忽略）
├── packages/           # NuGet 包缓存（git 忽略，CI 自动还原）
├── OLD/                # 旧项目 MKMusic 备份（git 忽略，不参与编译）
└── .github/workflows/
    └── ci.yml          # GitHub Actions 构建流程
```

`KGLite` 项目仅引用解决方案根目录下的 `icon.ico` 与 `packages/`，**不依赖 `OLD/` 中的任何文件**。

## 云端编译

### 前置条件

- [Git](https://git-scm.com/) 与 [GitHub CLI (`gh`)](https://cli.github.com/) 已安装并配置凭据
- 代码已推送到 GitHub 仓库

### 一键构建

在解决方案根目录执行：

```bat
build.bat "你的提交说明"
```

脚本会依次：

1. `git add` / `commit` / `push` 当前更改
2. `gh run watch` 等待 CI 完成
3. 失败时打印 `gh run view --log-failed` 日志
4. 成功时将 `KGLite.exe` 下载到 `publish/`

### 手动触发

```bat
git add .
git commit -m "your message"
git push
gh run watch
gh run download --name KGLite-singlefile-x64 --dir publish
```

### CI 构建流程

GitHub Actions（`windows-latest`）执行：

1. `nuget restore KGLite.sln`
2. `msbuild KGLite/KGLite.csproj /t:Rebuild /p:Configuration=Release /p:Platform=x64`
3. Fody/Costura 在 Rebuild 时将 NAudio、Newtonsoft.Json 等依赖织入 `KGLite.exe`
4. 复制单文件 exe 到 `publish/` 并校验无多余 DLL
5. 上传 artifact：`KGLite-singlefile-x64`

最终产物：`publish/KGLite.exe`（x64，单文件，可直接运行）。

## 开发说明

- 旧项目 `MKMusic` 已完整迁移至 `KGLite/`，命名空间统一为 `KGLite.*`
- 会话数据保存在 `%AppData%\MoewCSharp\KGLite\session.json`
- `OLD/` 仅作本地对照参考，已被 `.gitignore` 排除，不会进入版本库或 CI 构建

## License

[Eclipse Public License 2.0](LICENSE)
