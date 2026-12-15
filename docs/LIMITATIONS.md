# Limitações reais

Este documento descreve o que o Stein Animation **não** consegue fazer, ou faz com ressalvas. Tudo
aqui foi verificado em testes ou decorre diretamente das APIs públicas do Windows.

## 1. Não existe API para substituir a animação do DWM

O Windows 11 não expõe nenhuma forma suportada de trocar a animação de minimizar/restaurar do
Desktop Window Manager. As alternativas seriam injetar código no `dwm.exe` ou em outros processos,
o que exige privilégios, viola a integridade do sistema e é bloqueado por proteções do Windows.
**O Stein Animation não faz nada disso.** Em vez disso:

- desliga a animação nativa de minimizar **somente enquanto está em execução**
  (`SystemParametersInfo(SPI_SETANIMATION)` sem `SPIF_UPDATEINIFILE`, ou seja, sem gravar no perfil);
- desenha sua própria animação usando miniaturas DWM em uma janela sobreposta transparente.

Consequências:

- **A animação nativa de maximizar/restaurar também some** enquanto o aplicativo roda: o Windows
  controla minimizar e maximizar com a mesma configuração (`iMinAnimate`).
- Ao sair (pelo menu, `--exit`, desinstalação ou encerramento do Windows) a configuração é
  restaurada. Se o processo for morto à força, a próxima execução restaura a configuração
  automaticamente a partir de `%LOCALAPPDATA%\SteinAnimation\recovery.json`. Se o aplicativo nunca
  mais for executado após um encerramento forçado, reative em *Configurações → Acessibilidade →
  Efeitos visuais → Efeitos de animação* (ou execute o app uma vez).

## 2. Restaurar exige esconder a janela de destino

Durante a animação de restauração a janela real já está na tela; para que só a animação apareça,
ela é ocultada temporariamente com `WS_EX_LAYERED` + alfa 0 e reexibida ao fim (em ~0,5 s).
Isso **não é possível** — e a restauração acontece instantaneamente, sem efeito — para:

- janelas que já usam `WS_EX_LAYERED` (alguns players, launchers, apps com janelas translúcidas);
- aplicativos UWP/WinUI hospedados em `ApplicationFrameWindow` (Configurações, Calculadora etc.);
- janelas de processos elevados (administrador), por causa do UIPI — o Stein Animation roda sem
  privilégios de propósito;
- janelas "cloaked" pelo DWM.

Minimizar continua animado nesses casos sempre que a miniatura DWM estiver disponível.
Em máquinas lentas pode aparecer **um quadro** da janela real antes de ser ocultada.

## 3. Posição exata do ícone na barra de tarefas

A posição dos ícones pode ser lida por UI Automation (o Dock Magnification faz isso), mas o Windows
não informa por API pública **qual janela pertence a qual botão**, sobretudo com janelas agrupadas. O
destino do efeito Genie é, portanto, aproximado: **automático** (cursor sobre a barra → posição do cursor; caso contrário,
centro ou início da barra do monitor da janela, conforme o alinhamento configurado no Windows),
**centro**, **início** ou **cursor do mouse**. Isso é configurável globalmente e por monitor.

## 4. Janelas que nunca são animadas (por segurança)

UAC (`consent.exe`), tela de logon/bloqueio, diálogos de credenciais, janelas do shell (barra de
tarefas, área de trabalho), janelas com proteção de captura (`SetWindowDisplayAffinity`), janelas
muito pequenas e processos que você excluir. Isso é intencional.

## 5. Barra de tarefas com ocultação automática

Quando a barra está oculta, a animação mira a borda da tela onde ela aparece.

## 6. Qualidade das bordas × fluidez (modo por faixas)

Vale só com "Bordas lisas com a placa de vídeo" desligada ou em PCs sem suporte. Com a GPU, as bordas
são contínuas e o custo não depende da quantidade de faixas.

O DWM só desenha miniaturas retangulares, então a curva é sempre aproximada por degraus, e ele
compõe cada faixa separadamente: a taxa de quadros cai conforme o número de faixas sobe. Medido
numa janela maximizada de 1920×1032, no trecho mais pesado da animação:

| Modo | Quadros/s | Maior degrau na borda |
|---|---|---|
| 1.0.0 (160 faixas iguais) | 25 | 19 px |
| 64 faixas adaptativas | 52 | 16 px |
| 100 faixas adaptativas (≈ padrão) | 33 | 11 px |
| 160 faixas adaptativas | 20 | 7 px |

Números de uma única máquina (Radeon RX 7600). Janelas menores custam menos. Recortar a sobreposição com `SetWindowRgn` não
resolve: o DWM ignora a região ao desenhar miniaturas. Bordas com antisserrilhado verdadeiro
exigiriam capturar a janela e desenhar a malha em Direct3D.

## 7. Dock Magnification

O Windows não permite redimensionar os ícones nativos da barra por API pública; fazer isso exigiria
injetar código no Explorer, o que este projeto não faz. Por isso:

- o que cresce são **cópias ao vivo** dos ícones, desenhadas por cima da barra. Os ícones nativos
  continuam no lugar, por baixo, e recebem os cliques normalmente;
- os ícones **não se afastam** para abrir espaço, como no macOS: crescem no próprio lugar. O limite é
  1,8×, o máximo sem um ícone invadir o vizinho;
- a barra não muda de altura: o ícone cresce até ocupá-la quase toda. Só contadores de notificação
  podem passar um pouco da borda superior;
- os ícones ampliados são os originais dos aplicativos (128 px). A Pesquisa, os contadores de
  notificação e ícones que o aplicativo trocou ou não oferece vêm da imagem da barra (24 px a 100%):
  têm contorno liso, mas não ganham detalhe. No modo por faixas isso vale para todos;
- ao segurar o botão do mouse (arrastar ícones), a ampliação recua para não atrapalhar;
- só ícones simples são ampliados: botões com rótulo, caixa de pesquisa larga, relógio e bandeja do
  sistema ficam como estão. Barras verticais de ferramentas de terceiros também;
- a posição dos ícones é relida a cada 0,6 s enquanto o cursor está na barra. Ao abrir ou fechar um
  aplicativo com o mouse ali, a ampliação pode levar esse tempo para acertar a posição;
- depende da estrutura interna da barra do Windows 11 (nomes de classe expostos na acessibilidade). Se
  uma atualização do Windows mudá-la, o efeito simplesmente deixa de aparecer; a barra não é afetada.

## 8. Outros

- Feito para o Windows 11; testado no Windows 11 Pro build 26200 (x64, dois monitores, um em
  retrato). O manifesto declara Windows 10, mas o Windows 10 não foi testado. Mica só no
  Windows 11 22H2+.
- Testado apenas com escala de 100% nos dois monitores; o código trata DPI por monitor
  (Per-Monitor V2, testes unitários com 200%), mas escalas de 125–200% não foram verificadas
  em tela.
- A versão ARM64 é compilada e empacotada, mas **não foi testada em hardware ARM64**.
- Alvo .NET 9: o suporte da Microsoft ao .NET 8 e 9 terminou em novembro de 2026. A migração para
  .NET 10 (LTS) é direta (trocar `TargetFramework` e `global.json`) e é recomendada; não foi feita
  aqui porque o SDK do .NET 10 não estava disponível no ambiente de desenvolvimento.
- A interface usa renderização por software (CPU) para economizar ~65 MB de memória de vídeo;
  a animação Genie em si é composta pelo DWM na GPU. `STEIN_HARDWARE_UI=1` reativa a GPU na UI.
