# Arquitetura

```
SteinAnimation.App (WPF, bandeja, UI)          ─┐
    └─ SteinAnimation.Engine (thread STA, loop)  │  net9.0-windows
         └─ SteinAnimation.Platform (Win32/DWM)  ─┘
              └─ SteinAnimation.Core (lógica pura, net9.0, 100% testável)
```

| Projeto | Responsabilidade |
|---|---|
| `Core` | Geometria (`GenieMesh`, `DockSpace`), onda do Dock (`DockWave`), easing e linha do tempo, layout de telas e resolução do destino, configurações (modelo, validação, persistência atômica), política de janelas |
| `Platform` | P/Invoke, inspeção de janelas, monitores/barras de tarefas, janela sobreposta, faixas de miniatura DWM, ocultação de janela, ganchos WinEvent, `SPI_SETANIMATION`, registro de inicialização, medição de recursos |
| `Engine` | `DockMagnifier` (barra de tarefas) e `GenieEngine` (janelas), cada um em sua thread. O segundo orquestra: eventos → política → animação → quadros sincronizados com `DwmFlush`; recuperação após falha |
| `App` | Composição, UI MVVM, tema/Mica, bandeja, instância única, log local |

## Fluxo de minimizar

1. `EVENT_SYSTEM_FOREGROUND`/`EVENT_OBJECT_LOCATIONCHANGE` (limitado ao processo em primeiro plano)
   e `EVENT_SYSTEM_MOVESIZEEND` mantêm um cache da geometria das janelas — no evento
   `MINIMIZESTART` a janela já está em -32000,-32000, então a posição vem do cache ou de
   `GetWindowPlacement`.
2. `WindowPolicy` decide se a janela pode ser animada (sistema, UAC, protegida, excluída...).
3. `TargetResolver` escolhe a barra de tarefas e o ponto de destino (monitor da janela, cursor,
   alinhamento da barra, barra oculta).
4. `ThumbnailStrips` registra N miniaturas DWM da janela na `OverlayWindow`
   (`WS_EX_LAYERED | TRANSPARENT | TOOLWINDOW | TOPMOST | NOACTIVATE`, color key preta, `HTTRANSPARENT`).
5. A cada quadro: `AnimationTimeline` → easing → `GenieMesh.Build` gera o retângulo de origem e
   destino de cada faixa → `DwmUpdateThumbnailProperties` (só para faixas que mudaram) → `DwmFlush`.
6. Ao terminar, as miniaturas são liberadas e a sobreposição volta a um pool (máx. 2).

## Fluxo de restaurar

Igual, invertido no tempo. Antes do primeiro quadro, a janela real é ocultada com
`WS_EX_LAYERED` + alfa 0 (`WindowHider`); a miniatura DWM continua mostrando o conteúdo. No fim,
o estilo original é restaurado. Uma animação em andamento pode ser revertida
(`AnimationTimeline.Reverse`) sem salto.

## Malha Genie

No espaço da barra (a barra sempre "embaixo", `DockSpace` converte as 4 bordas):

- fase de curva: as bordas laterais se afunilam até a largura do alvo com a função
  `u^a / (u^a + (1-u)^a)`, `a = 1 + 4·curvatura`; a duração dessa fase vem da intensidade;
- fase de sucção: a janela desliza para dentro da linha da barra mantendo seu comprimento;
- esmaecimento opcional após 80% do progresso.

As faixas **não** têm a mesma altura: `GenieMesh` mede a inclinação das paredes do funil a cada
quadro e concentra as faixas onde a borda mais se desloca, o que reduz os degraus sem aumentar a
quantidade. As divisões caem em pixels inteiros, então as linhas do conteúdo são copiadas, não
reamostradas. A quantidade vem de `GenieSettings.EffectQuality` (48 a 240 faixas em janelas grandes,
96 no padrão de 50%). Com `SmoothEdges`, uma segunda camada a 50% de opacidade preenche o vão entre
faixas vizinhas.

## Renderização na GPU

`GenieAnimation` começa com as faixas e troca para a GPU assim que a textura fica pronta (cerca de
30 ms, quando a janela quase não mudou de forma). As duas formas usam a mesma curva
(`GenieMesh.ComputeFrame`).

- `WindowCapture`: uma janela auxiliar fora da tela mostra a miniatura DWM em tamanho real e é capturada
  com `Windows.Graphics.Capture`. Assim há imagem ao vivo até de janelas minimizadas, só com API pública.
- `GpuOverlay`: janela sem superfície GDI, com cadeia de troca DirectComposition. Cada quadro é
  apresentado inteiro; com faixas, o DWM podia compor metade de um quadro e metade do seguinte.
- O shader calcula as paredes do funil em cada pixel, suaviza a borda de forma analítica e amostra com
  mipmaps e filtro anisotrópico.
- `GpuStagePool`: dispositivo e superfícies reaproveitados por thread. Qualquer falha (sem suporte,
  driver reiniciado) devolve o efeito às faixas, sem interrompê-lo.

## Dock Magnification

`DockMagnifier` roda numa thread própria, sem depender do `GenieEngine`; os dois só compartilham as
configurações e as peças de `Platform` (`OverlayWindow`, `ThumbnailStrips`).

1. Ocioso: lê a posição do cursor a cada 50 ms e nada mais. Desligado: a thread dorme.
2. `TaskbarIcons.TaskbarAt` (`WindowFromPoint`) diz se há uma barra visível sob o cursor; uma barra
   coberta por tela cheia não conta.
3. `TaskbarIcons.Locate` lê os retângulos dos botões por UI Automation, sempre em segundo plano e com
   cache, porque leva dezenas de milissegundos.
4. `DockWave` (puro, em `Core`) calcula a escala de cada ícone pela distância ao cursor: mistura de
   queda linear e cosseno conforme a suavidade, com raio medido em ícones. `Approach` aproxima a escala
   atual da desejada de forma exponencial, igual em qualquer taxa de quadros.
5. `DockBar` mantém uma sobreposição por barra e uma miniatura DWM por ícone. O recorte contém só o
   ícone (sem o indicador de aplicativo aberto) e cresce dentro da barra, cobrindo o original. Com a GPU, a
   placa translúcida do botão é removida e o ícone nativo é coberto com o fundo da própria barra,
   interpolado das margens vazias do botão (`ScreenPatch`, uma leitura ao entrar na barra).
   O desenho vem do ícone original do aplicativo em 128 px (`AppIcons`, pela API do shell, a partir do
   identificador do botão). `IconMatch` só o aceita se for a mesma imagem que a barra mostra; o shader
   mantém ao vivo o que a barra desenha por cima dele, como contadores. Durante um clique o Windows
   encolhe o ícone e põe a barra por cima de tudo: a imagem fica congelada por 700 ms e a sobreposição
   volta ao topo a cada quadro.
   As medidas saem da altura do botão, então seguem o DPI de cada monitor.
6. Quando o cursor sai, as escalas voltam a 1 e tudo é liberado.

## Segurança e robustez

- Nenhuma injeção, nenhum serviço, nenhum privilégio (`asInvoker`). Ganchos fora de processo com
  `WINEVENT_SKIPOWNPROCESS`.
- `recovery.json` registra a alteração do `SPI` e janelas ocultas; ao iniciar, a recuperação
  confere PID, classe e alfa antes de reexibir qualquer janela.
- Encerramento: `--exit`, menu Sair, fim de sessão e exceções fatais restauram o estado.
- Configurações: JSON validado e normalizado (limites, NaN, enums desconhecidos), arquivos > 256 KB
  rejeitados, arquivo corrompido renomeado para `.corrupt`, gravação atômica.
