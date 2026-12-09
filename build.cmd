@echo off
rem StaticSceneryPloppables build: C# first (its deploy step clears the mod folder),
rem then the UI bundle written straight into the mod folder root beside the dlls (MoveIt layout).
rem Env vars are required, see README.md (ModPostProcessor needs .NET6 + proxy bypass).
rem
rem Chinese documentation is at the BOTTOM of this file, below the final "exit /b".
rem Two rules for this file, both easy to break without noticing:
rem   1. Keep CRLF line endings (.gitattributes enforces it). With LF endings cmd.exe
rem      mis-reads any batch file that contains multi-byte text, wherever it is in the file.
rem   2. Keep everything above the final "exit /b" ASCII-only. cmd.exe parses those lines
rem      with the console code page, which garbles non-ASCII text.
rem The Chinese documentation therefore lives below that marker, where cmd never reads.

rem ---- Environment variables required for building on this machine ----
rem DOTNET_ROOT: ModPostProcessor (the toolchain's post-build step) runs on .NET 6.
set "DOTNET_ROOT=C:\Users\10135\.dotnet"
rem HTTP_PROXY / NO_PROXY: that step starts a local HTTP service which the system proxy
rem would intercept, so point the proxy at a dead port and exempt the loopback address.
set "HTTP_PROXY=http://127.0.0.1:9"
set "NO_PROXY=localhost,127.0.0.1"
rem Clear "roll forward to latest patch" so the runtime pinned by DOTNET_ROOT is used.
set "DOTNET_ROLL_FORWARD="
rem Game user data folder: the deploy step writes to Mods\MODNAME underneath it.
set "CSII_USERDATAPATH=C:\Users\10135\AppData\LocalLow\Colossal Order\Cities Skylines II"

rem ---- Safety gate: never build while the game is running. ----
rem The deploy step DELETES Mods\StaticSceneryPloppables first, then copies.
rem If the game holds the dll, the copy fails (MSB3231) AFTER the folder was wiped,
rem leaving a broken install (missing main dll / images -> empty panel, white models).
tasklist /FI "IMAGENAME eq Cities2.exe" 2>nul | find /I "Cities2.exe" >nul
if not errorlevel 1 (
    echo.
    echo [ABORT] Cities2.exe is running.
    echo         Close the game completely before building, otherwise the deploy step
    echo         wipes Mods\StaticSceneryPloppables and fails to restore the dll.
    echo.
    exit /b 2
)

rem ---- Step 1: C# (this also deploys into the game's mod folder) ----
cd /d "%~dp0StaticSceneryPloppables"
dotnet build -c Release %*
if errorlevel 1 exit /b 1

rem ---- Step 2: UI bundle (written into the same deploy folder) ----
cd /d "%~dp0ssp-ui"
call npm run build

rem Hand npm's exit code back to the caller and stop here.
rem Everything below this line is documentation only and is never executed.
exit /b %errorlevel%

rem =====================================================================================
rem 以下为中文说明。脚本在上面一行已经退出，cmd 不会读取这里的内容，
rem 所以这里可以放心使用中文——请不要在这一段里添加任何命令，加了也不会执行。
rem 注意：本文件必须保持 CRLF 换行（原因与保证办法见文件头）。
rem =====================================================================================
rem
rem 【这个脚本做什么】
rem 一键构建：先编 C#，再打前端 UI 包。顺序不能反——C# 的部署步骤会「先清空」模组
rem 部署目录再复制，而前端产物（.mjs 和 images）是直接写进同一个目录的，
rem 所以前端必须在 C# 之后构建，否则会被清掉。
rem（前端产物放在模组目录根、与 dll 并排，这是对照 MoveIt 得出的布局。）
rem
rem 【用法】
rem 直接运行 build.cmd。附加参数会原样传给 dotnet build，例如：
rem     build.cmd /p:SspDiagnostics=true      编译进诊断代码
rem
rem 【环境变量为什么这样设】
rem DOTNET_ROOT        官方工具链的后处理步骤（ModPostProcessor）需要 .NET 6 运行时。
rem HTTP_PROXY         那一步会启动一个本地 HTTP 服务，会被系统代理拦截；
rem                    这里把代理指向一个不存在的端口来「绕开」，
rem NO_PROXY           并让本地回环地址（localhost、127.0.0.1）不走代理。
rem DOTNET_ROLL_FORWARD 清空「滚动到最新补丁版」设置，固定使用 DOTNET_ROOT 指向的运行时。
rem CSII_USERDATAPATH  游戏用户数据目录：决定产物部署到它下面的 Mods\模组名\ 里。
rem
rem 【安全闸门：游戏运行时禁止构建】
rem 部署步骤会「先删除 Mods\StaticSceneryPloppables 再复制」。
rem 游戏开着时 dll 被占用，复制会失败（MSB3231），但目录已经被清空了，
rem 结果留下一个残缺的部署（缺主 dll / 缺 images）：
rem 表现是面板没有条目、存档里已摆放的建筑变成白模。
rem 所以脚本一开始就检查 Cities2.exe，游戏没关就中止并返回 2。
rem csproj 里还有一道同样的闸门，覆盖 dotnet build / dotnet publish / IDE 这些入口。
rem
rem 【注意：本地部署与订阅版会冲突】
rem 这个脚本会把模组部署到游戏的 Mods\StaticSceneryPloppables。
rem 如果同时订阅了 Paradox Mods 上的同一个模组，游戏会把两份都加载（工具栏出现两个
rem 按钮、目录重复）。要在本地调试，请先在启动器里退订或停用订阅版。
rem =====================================================================================
