# Contributing to WinCenter / Contribuindo com o WinCenter

Thank you for your interest in contributing! / Obrigado pelo interesse em contribuir!

## How to Build Locally / Como Compilar Localmente
WinCenter has zero external SDK dependencies — it compiles directly using the built-in .NET Framework 4.8 C# compiler on Windows 10/11:

```powershell
git clone https://github.com/Caddinsk/WinCenter.git
cd WinCenter
.\build.ps1
```

## Pull Request Guidelines
1. Fork the repository and create a branch from `main` (e.g., `feat/my-feature` or `fix/my-fix`).
2. Keep C# code compatible with C# 5.0 syntax (`csc.exe` on .NET Framework 4.8).
3. Test `.\build.ps1` and launch `dist\WinCenter.exe` before submitting.
4. Keep commits clear and concise (Conventional Commits preferred: `feat:`, `fix:`, `docs:`).
