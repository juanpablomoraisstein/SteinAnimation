# Stein Animation

> Até a versão 1.0.0 o projeto se chamava **Genie Windows**. O instalador 1.1.0 substitui a versão
> antiga e importa as configurações na primeira execução.

Efeito **Genie** (estilo macOS) para minimizar e restaurar janelas reais no **Windows 11**.
A janela é deformada em uma malha que "escorre" até a barra de tarefas ao minimizar e
emerge dela ao restaurar — seguindo a posição da barra (inferior, superior, esquerda, direita),
múltiplos monitores e DPI por monitor.

- Aplicativo de bandeja leve (WPF, .NET 9), **sem administrador, sem serviço, sem injeção de DLL,
  sem rede, sem telemetria**.
- Renderização na GPU pelo próprio DWM (miniaturas DWM desenhadas em faixas).
- Instalador MSI por usuário com desinstalador, atalho no Menu Iniciar e ícone.

> **Leia [docs/LIMITATIONS.md](docs/LIMITATIONS.md).** O Windows não oferece uma API para
> substituir a animação de minimizar do DWM. O Stein Animation usa uma técnica documentada e
> reversível (detalhes abaixo) que tem limites reais, descritos sem rodeios.

## Recursos

| Área | O que existe |
|---|---|
| Efeito | Minimizar e restaurar com malha Genie; reversão no meio da animação; até 8 animações simultâneas |
| Personalização | Duração, velocidade, intensidade, curvatura, 9 curvas de easing, esmaecimento, qualidade do efeito (0–100%), suavização de bordas opcional, ponto de destino (automático, centro/início da barra, cursor) |
| Monitores | Ativar/desativar e ponto de destino por monitor; barra em qualquer borda; DPI por monitor (Per-Monitor V2) |
| Sistema | Iniciar com o Windows (chave Run do usuário, visível no Gerenciador de Tarefas), iniciar na bandeja, pausar, restaurar padrões, exclusão por processo, respeitar "efeitos de animação" do Windows (opcional) |
| Interface | Painel com status e consumo de recursos, pré-visualização interativa, tema claro/escuro/sistema com Mica, ícone na bandeja |
| Segurança | Nunca toca UAC, tela de bloqueio, credenciais, janelas protegidas (`WDA_*`), shell; recuperação automática após falha |

## Como funciona (resumo)

1. Ganchos **WinEvent fora de processo** (`SetWinEventHook`, sem DLL injetada) detectam
   `EVENT_SYSTEM_MINIMIZESTART/END`.
2. A animação nativa de minimizar é desligada **apenas durante a sessão do aplicativo**
   (`SPI_SETANIMATION` sem gravar no perfil) e religada ao sair — inclusive após travamento,
   graças a um arquivo de recuperação.
3. O conteúdo da janela vem de **miniaturas DWM** (`DwmRegisterThumbnail`), recortadas em N faixas
   horizontais e posicionadas a cada quadro em uma sobreposição transparente, sem foco e que não
   recebe cliques. O DWM compõe tudo na GPU.
4. A geometria da malha é calculada no espaço da barra de tarefas, então a mesma matemática serve
   para as quatro bordas.

Detalhes em [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Instalação

Baixe `SteinAnimation-<versão>-x64.msi` (ou `arm64`) nas *Releases* e execute — não pede
administrador. Instala em `%LOCALAPPDATA%\Programs\SteinAnimation`. Há também um `.zip` portátil.
Veja [docs/INSTALL.md](docs/INSTALL.md).

Linha de comando: `SteinAnimation.exe --tray` (inicia na bandeja), `--exit` (encerra a instância em
execução de forma limpa).

## Desempenho medido (x64, Windows 11, 2 monitores)

| Métrica | Resultado |
|---|---|
| Ocioso na bandeja | 16 MB privados (working set 67 MB), CPU 0,000% em 20 s |
| Janela de configurações aberta | ~48 MB privados |
| Depois de fechar a janela | ~49 MB privados, CPU 0% |
| Cálculo da malha (160 faixas) | ~25 µs por quadro |
| Atualização das miniaturas (qualidade padrão / máxima) | ~2,1 ms / ~5,2 ms por quadro |
| Vazamentos em 20 ciclos | objetos USER 15→15, GDI 3→3, handles 396→396 |

Metodologia em [docs/TESTING.md](docs/TESTING.md).

## Compilar

Requer .NET SDK 9.0.3xx.

```powershell
dotnet build SteinAnimation.sln -c Release
dotnet test SteinAnimation.sln -c Release
.\build-release.ps1 -Runtime win-x64     # zip portátil + MSI
```

Veja [docs/BUILDING.md](docs/BUILDING.md).

## Privacidade

Nenhum acesso à rede. Arquivos locais apenas: configurações em
`%APPDATA%\SteinAnimation\settings.json`, log e arquivo de recuperação em
`%LOCALAPPDATA%\SteinAnimation`. Desinstalar mantém suas configurações; apague essas pastas para
remover tudo.

## Licença

[MIT](LICENSE).
