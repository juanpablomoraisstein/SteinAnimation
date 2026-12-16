<p align="center">
  <img src="assets/icon-256.png" width="128" alt="Logo do Stein Animation">
</p>

<h1 align="center">Stein Animation</h1>

## ⬇️ Baixar

### [Baixar o instalador para Windows 11](https://github.com/juanpablomoraisstein/SteinAnimation/releases/latest/download/SteinAnimation-Setup.exe)

Abra o arquivo `SteinAnimation-Setup.exe` e siga o instalador. Não precisa instalar mais nada nem ser administrador.

PC com processador ARM (Snapdragon)? Use [este instalador](https://github.com/juanpablomoraisstein/SteinAnimation/releases/latest/download/SteinAnimation-Setup-arm64.exe).
Todas as versões estão em [Releases](https://github.com/juanpablomoraisstein/SteinAnimation/releases).

> O instalador ainda não tem assinatura digital, então o Windows pode avisar que o aplicativo não é
> reconhecido. Baixe somente desta página; para continuar, use **Mais informações > Executar assim mesmo**.

## Sobre

> Até a versão 1.0.0 o projeto se chamava **Genie Windows**. O instalador atual substitui a versão
> antiga e importa as configurações na primeira execução.

Efeito **Genie** (estilo macOS) para minimizar e restaurar janelas reais no **Windows 11**.
A janela é deformada em uma malha que "escorre" até a barra de tarefas ao minimizar e
emerge dela ao restaurar — seguindo a posição da barra (inferior, superior, esquerda, direita),
múltiplos monitores e DPI por monitor.

**Dock Magnification**: ao passar o mouse pela barra de tarefas, o ícone sob o cursor cresce e os
vizinhos acompanham em onda, como no Dock do macOS. É uma opção separada: use só o Genie, só o Dock
ou os dois.

- Aplicativo de bandeja leve (WPF, .NET 9), **sem administrador, sem serviço, sem injeção de DLL,
  sem rede, sem telemetria**.
- Renderização com Direct3D: bordas curvas e suavizadas, sem degraus. Sem suporte na placa, usa
  miniaturas DWM em faixas.
- Instalador `SteinAnimation-Setup.exe` (ou MSI) por usuário com desinstalador, atalho no Menu Iniciar e ícone.

> **Leia [docs/LIMITATIONS.md](docs/LIMITATIONS.md).** O Windows não oferece uma API para
> substituir a animação de minimizar do DWM. O Stein Animation usa uma técnica documentada e
> reversível (detalhes abaixo) que tem limites reais, descritos sem rodeios.

## Recursos

| Área | O que existe |
|---|---|
| Efeito | Minimizar e restaurar com malha Genie; reversão no meio da animação; até 8 animações simultâneas |
| Dock Magnification | Liga/desliga próprio, intensidade (até 1,8×), raio de influência, velocidade, suavidade da onda; todos os monitores com barra; cliques, menus e indicadores continuam sendo os nativos |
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
3. O conteúdo da janela vem de uma **miniatura DWM** (`DwmRegisterThumbnail`), que funciona mesmo com a
   janela minimizada. Ela é transformada em textura (`Windows.Graphics.Capture` de uma janela auxiliar
   do próprio aplicativo) e um shader a deforma, pixel a pixel, em uma sobreposição transparente, sem
   foco e que não recebe cliques.
4. A geometria da malha é calculada no espaço da barra de tarefas, então a mesma matemática serve
   para as quatro bordas.

O Dock Magnification não altera a barra de tarefas: lê a posição dos ícones pela API pública de
acessibilidade (UI Automation) e desenha cópias ampliadas (miniaturas DWM da própria barra) por cima,
numa sobreposição que não recebe cliques.

Detalhes em [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Instalação

Baixe `SteinAnimation-Setup.exe` (em ARM64, `SteinAnimation-Setup-arm64.exe`) nas *Releases* e
execute — não pede administrador. Instala em `%LOCALAPPDATA%\Programs\SteinAnimation`. Há também o MSI e um `.zip` portátil.
Veja [docs/INSTALL.md](docs/INSTALL.md).

Linha de comando: `SteinAnimation.exe --tray` (inicia na bandeja), `--exit` (encerra a instância em
execução de forma limpa).

## Desempenho medido (x64, Windows 11, 2 monitores)

| Métrica | Resultado |
|---|---|
| Ocioso na bandeja (os dois efeitos ligados) | 81 MB privados com a placa de vídeo pronta (17 MB no modo por faixas), menos de 0,1% de um núcleo em 20 s |
| Dock Magnification em movimento | 118 quadros/s, ~5% de um núcleo |
| Efeito Genie (janela de teste, mesma duração) | 166 quadros com a GPU, 0,4 ms de CPU por quadro; 93 quadros por faixas, 1,5 ms |
| Janela de configurações aberta | ~48 MB privados |
| Depois de fechar a janela | ~49 MB privados, CPU ~0% |
| Cálculo da malha (160 faixas) | ~25 µs por quadro |
| Atualização das miniaturas (qualidade padrão / máxima) | ~2,1 ms / ~5,2 ms por quadro |
| Vazamentos em 20 ciclos | objetos USER 15→15, GDI 3→3, handles 396→396 |

Metodologia em [docs/TESTING.md](docs/TESTING.md).

## Compilar

Requer .NET SDK 9.0.3xx.

```powershell
dotnet build SteinAnimation.sln -c Release
dotnet test SteinAnimation.sln -c Release
.\build-release.ps1 -Runtime win-x64     # Setup.exe + MSI + zip portátil
```

Veja [docs/BUILDING.md](docs/BUILDING.md).

## Privacidade

Nenhum acesso à rede. As imagens das janelas e da barra ficam só na memória durante o efeito; nada é
gravado ou enviado. Arquivos locais apenas: configurações em
`%APPDATA%\SteinAnimation\settings.json`, log e arquivo de recuperação em
`%LOCALAPPDATA%\SteinAnimation`. Desinstalar mantém suas configurações; apague essas pastas para
remover tudo.

## Licença

[MIT](LICENSE). Bibliotecas de terceiros: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
