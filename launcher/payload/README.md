# launcher/payload

构建时在此生成 `XECToolPayload.zip`（内嵌的完整运行环境），该 zip 不入库。

请从仓库根目录运行：

```powershell
python scripts\build-release.py --dotnet "C:\Program Files\dotnet\dotnet.exe"
```

脚本会自动生成该文件并把最终单文件 exe 输出到 `dist/XECTool.exe`。
