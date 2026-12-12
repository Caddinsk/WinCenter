<p align="center">
  <img src="assets/banner.svg" width="100%" alt="WinCenter Banner" />
</p>

<p align="center">
  <a href="https://github.com/Caddinsk/WinCenter/releases/latest">
    <img alt="Download Latest Release" src="https://img.shields.io/github/v/release/Caddinsk/WinCenter?style=for-the-badge&color=00D4FF&labelColor=0D0D12&label=Download" />
  </a>
  <img alt="Platform" src="https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-FFFFFF?style=for-the-badge&labelColor=0D0D12" />
  <img alt="License" src="https://img.shields.io/badge/License-MIT-2DD4BF?style=for-the-badge&labelColor=0D0D12" />
  <a href="https://github.com/Caddinsk/WinCenter/actions">
    <img alt="Build Status" src="https://img.shields.io/github/actions/workflow/status/Caddinsk/WinCenter/release.yml?style=for-the-badge&labelColor=0D0D12&label=Build" />
  </a>
</p>

<p align="center">
  <a href="#-português-pt-br">🇧🇷 Português</a> &nbsp;·&nbsp;
  <a href="#-english">🇺🇸 English</a> &nbsp;·&nbsp;
  <a href="https://github.com/Caddinsk/WinCenter/releases/latest">⬇️ Download WinCenter.exe</a>
</p>

---

## 🇧🇷 Português (PT-BR)

**WinCenter** é um painel de controle minimalista, nativo em **C# WPF** (~342 KB, zero dependências) para Windows 10 e Windows 11 — criado para quem quer controle real sobre **energia, downloads noturnos, inicialização, processos e conexões de rede** sem programas pesados em segundo plano.

### Principais Recursos

| Módulo | O que faz |
| :--- | :--- |
| **⚡ Modo Download** | Cria/gerencia plano econômico (CPU `30%–80%`, Turbo Boost off, suspensão bloqueada), **apaga monitores**, **silencia o áudio** à noite e **desliga/suspende automaticamente ao ficar sem tráfego** — com **proteção de SSD** (espera a Steam/Epic terminar de descompactar) e aviso de 60s (`+10m` / `Cancelar`). |
| **🚀 Inicialização** | Lista tudo que inicia com o Windows (**Registro Usuário/Sistema, Pastas Inicializar e Apps UWP**), verifica **assinatura digital**, copia **SHA-256** e ativa/desativa com reversão nativa (`StartupApproved`). |
| **📊 Processos** | Monitor rápido de processos com busca, ordenação por RAM/CPU/A–Z, verificação de assinatura + SHA-256 e encerramento em 1 clique. |
| **🌐 Rede & Auditoria** | Usa `GetExtendedTcpTable` nativo (`iphlpapi.dll`) para mostrar em milissegundos **todos os processos conectados à internet** (`IP Remoto:Porta`), permitindo auditar ou encerrar conexões na hora. |
| **🧹 Sistema & Noir UI** | Fundo dot-matrix com **partículas animadas na GPU** (pausa automática ao minimizar para a bandeja), bandeja do sistema, saúde dos discos, limpeza de temporários, flush DNS e reinício do Explorer. |

### Como Usar
1. Baixe **`WinCenter.exe`** na página de **[Releases](https://github.com/Caddinsk/WinCenter/releases/latest)**.
2. Execute diretamente — 100% portável, sem instalador (preferências salvas em `%APPDATA%\WinCenter\`).
3. Ao fechar (`✕`), o WinCenter **restaura automaticamente o seu plano de energia original e o áudio**.

### Compilar do Zero (Zero SDKs externos)
Usa o compilador nativo C#/.NET 4.8 já presente no Windows 10/11:
```powershell
git clone https://github.com/Caddinsk/WinCenter.git
cd WinCenter
.\build.ps1
```

---

## 🇺🇸 English

**WinCenter** is a lightweight, native **C# WPF** (~342 KB, zero dependencies) Windows 10/11 command center designed for **low-power overnight downloads, startup control, live process & TCP network auditing, and quick maintenance** — wrapped in a clean, pitch-black noir interface.

### Highlights
- **Low-Power Download Mode:** Automatically applies a dedicated eco power plan (configurable `30%–80%` CPU cap, boost off, sleep prevented), turns off all monitors, optionally mutes audio, and **auto-shuts down / suspends when network traffic drops** — with **SSD decompression protection** (waits while Steam/Epic is extracting files) and a 60-second cancel/snooze grace window.
- **Startup Manager:** Inspect and toggle Registry (`HKCU`/`HKLM`), Startup folders, and UWP Store apps with digital signature & SHA-256 verification.
- **Processes & Live Network Audit:** Native `iphlpapi.dll` (`GetExtendedTcpTable`) connection monitor showing every active external connection by process, plus instant signature & SHA-256 inspection.
- **GPU-Accelerated Noir UI & Tray:** Animated dot-matrix background that automatically pauses when minimized to the System Tray for 0% idle overhead.

### Quick Start
Download **`WinCenter.exe`** from **[Latest Release](https://github.com/Caddinsk/WinCenter/releases/latest)** and run directly — no installer or runtime needed.

---

## 🤝 Contributing & License

Contributions, bug reports, and feature ideas are welcome! See [CONTRIBUTING.md](CONTRIBUTING.md) and [SECURITY.md](SECURITY.md).  
Distributed under the **MIT License** — see [LICENSE](LICENSE).
