<p align="center">
  <img src="assets/logo.png" width="96" alt="WinCenter Logo" />
</p>

<h1 align="center">WinCenter</h1>

<p align="center">
  <strong>Controle total do Windows em um executável nativo, ultraleve (~342 KB) e minimalista.</strong><br/>
  Modo Download Econômico com desligamento automático inteligente, Gerenciador de Inicialização, Auditoria de Processos &amp; Rede e Manutenção Rápida.
</p>

<p align="center">
  <img alt="Platform" src="https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-00D4FF?style=flat-square&logo=windows&logoColor=white" />
  <img alt="License" src="https://img.shields.io/badge/License-MIT-ffffff?style=flat-square" />
  <img alt="Dependencies" src="https://img.shields.io/badge/Depend%C3%AAncias-Zero%20(WPF%20Nativo)-2DD4BF?style=flat-square" />
</p>

---

## Principais Recursos

### ⚡ Modo Download Econômico
- **Plano de energia dedicado automático**: cria/reutiliza um perfil econômico com CPU limitada (`30%`, `45%`, `60%` ou `80%`), Turbo Boost desativado, PCIe em economia máxima e suspensão bloqueada — mantendo downloads ativos mesmo com monitores apagados.
- **Apagar monitores em 1 clique** (ou automaticamente após 3s ao ativar o modo).
- **Desligamento automático sem tráfego**: desliga, suspende, hiberna ou restaura seu plano original quando a velocidade de rede fica abaixo do limite escolhido pelo tempo configurado (`3` a `30 min`).
- **Proteção contra descompactação (Steam / Epic / Xbox)**: monitora a atividade de disco (`MB/s`) e aguarda o SSD concluir a instalação antes de iniciar a contagem de desligamento.
- **Aviso regressivo de 60 segundos** com botões `+10m` (adiar) e `Cancelar`.
- **Silenciar áudio à noite**: muta o Windows ao ativar e devolve o volume automaticamente ao encerrar.
- **Gráfico ao vivo (60s)** + telemetria em tempo real de Rede, Disco, Total Baixado e Pico.
- **Restauração automática**: ao fechar o aplicativo, restaura automaticamente o seu plano de energia original.

### 🚀 Gerenciador de Inicialização
- Lista todos os itens que iniciam com o Windows: **Registro (Usuário e Sistema)**, **Pastas Inicializar** e **Apps Windows (UWP / Store)**.
- Verifica **Assinatura Digital** de cada executável e permite copiar o **SHA-256** em 1 clique.
- Ativa, desativa (de forma reversível via `StartupApproved` nativo) ou remove itens diretamente.

### 📊 Processos & 🌐 Rede (Auditoria Manual)
- **Processos**: busca instantânea, ordenação por RAM / CPU / A–Z, encerramento rápido, inspeção de assinatura digital e hash **SHA-256**.
- **Rede**: usa `GetExtendedTcpTable` nativo (`iphlpapi.dll`) para listar em milissegundos todos os processos com conexões externas ativas (`IP Remoto:Porta`), permitindo auditar ou encerrar processos suspeitos na hora.

### 🧹 Sistema & Design Noir Animado
- Interface minimalista pitch-black (`#050507`) com **fundo animado de partículas na GPU** (pausa automaticamente ao minimizar para a bandeja para 0% de overhead).
- **Bandeja do sistema (System Tray)** com menu de acesso rápido.
- Monitor visual dos discos locais, limpeza segura de temporários, flush de DNS e reinício rápido do Windows Explorer.

---

## Como Baixar e Usar

1. Acesse a aba **[Releases](https://github.com/Caddinsk/WinCenter/releases/latest)** do repositório e baixe o arquivo único **`WinCenter.exe`** (~342 KB).
2. Execute diretamente — **não precisa instalar nada** (100% portável, salva suas preferências em `%APPDATA%\WinCenter\`).
3. Minimize (`—`) para manter rodando discretamente na bandeja do sistema.

---

## Como Compilar do Zero (Zero SDKs Externos!)

O projeto usa o compilador nativo **C# / WPF do .NET Framework 4.8** já incluído no Windows 10 e Windows 11. Basta rodar:

```powershell
git clone https://github.com/Caddinsk/WinCenter.git
cd WinCenter
.\build.ps1
```

O executável compilado será gerado em `dist\WinCenter.exe`.

Para gerar o ícone multi-resolução (`.ico` + `logo.png`) a partir do script vetorial:

```powershell
.\scripts\generate-icon.ps1
```

---

## Estrutura do Projeto

```text
WinCenter/
├── assets/
│   ├── icon.ico               # Ícone multi-resolução (16px a 256px)
│   └── logo.png               # Logo 512x512
├── src/
│   ├── Program.cs             # Ponto de entrada e instância única
│   ├── MainWindow.xaml        # Interface Noir Minimalista em WPF
│   ├── MainWindow.cs          # Animação GPU, bandeja e lógica das 5 abas
│   ├── NativeWin32.cs         # Win32 APIs (Energia, Monitores, Core Audio, TCP)
│   ├── SystemServices.cs      # Planos de energia, Startup, Processos, Discos
│   └── AssemblyInfo.cs        # Metadados do executável
├── scripts/
│   └── generate-icon.ps1      # Gerador vetorial do ícone .ico e logo.png
├── .github/workflows/
│   └── release.yml            # Build e Release automático no GitHub Actions
├── dist/
│   └── WinCenter.exe     # Executável portável compilado
├── build.ps1                  # Script de compilação 1-clique
└── LICENSE                    # Licença MIT
```

---

## Publicando uma Release no GitHub

Este repositório já inclui **GitHub Actions** (`.github/workflows/release.yml`). Ao criar uma tag de versão:

```bash
git tag v1.0.0
git push origin v1.0.0
```

O GitHub compila automaticamente o `WinCenter.exe` em um runner Windows limpo e publica o executável pronto para download na página de **Releases**!

## Licença

Distribuído sob a licença **MIT**. Veja [LICENSE](LICENSE) para mais detalhes.
