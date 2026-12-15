# Testes

```powershell
dotnet test SteinAnimation.sln -c Release                                 # tudo (precisa de área de trabalho)
dotnet test SteinAnimation.sln -c Release --filter "Category!=Desktop"    # o que roda em CI sem sessão interativa
```

## Suítes

| Projeto | Testes | Conteúdo |
|---|---|---|
| `SteinAnimation.Core.Tests` | 173 | malha Genie (formas, limites, 4 bordas, monotonicidade, opacidade), transformações de borda, easing, linha do tempo e reversão, resolução de destino (multi-monitor, DPI 100% e 200%, barra oculta, cursor), validação/normalização e persistência das configurações (arquivos corrompidos, grandes, gravação atômica), política de janelas; Dock: distância do cursor, onda, transições, raio, DPI 100–200%, coordenadas negativas, troca de botões |
| `SteinAnimation.Platform.Tests` | 30 | integração real com Win32/DWM e o motor |

Os testes de integração abrem uma janela auxiliar (`SteinAnimation.TestTarget`, verde com uma faixa
magenta), minimizam e restauram de verdade e **capturam a tela** durante a animação para conferir
que a faixa magenta aparece onde a malha deveria estar. Também cobrem:

- miniaturas DWM de janelas minimizadas; ocultação/reexibição de janela de outro processo;
- pausa (restaura a animação do Windows), exclusão por processo, reversão no meio da animação;
- **estabilidade**: 20 ciclos minimizar/restaurar sem vazamento de objetos USER/GDI e handles;
- **recuperação de falha**: estado gravado por um "processo morto" é restaurado na inicialização;
- iniciar/parar duas vezes; registro de inicialização (em uma chave de teste, nunca na chave Run real);
- **desempenho**: cálculo da malha e atualização de miniaturas dentro do orçamento de um quadro.

Os testes do Dock usam as barras de tarefas reais com um **cursor simulado** (o mouse não se move):
ícones encontrados em cada barra, onda nos vários monitores, pixels alterados na tela, cliques ainda
chegando à barra, ligar/desligar em execução, Genie + Dock juntos e cada um sozinho, 18 ciclos sem
vazamento e consumo parado/em movimento.

Feche o Stein Animation instalado antes de rodar a suíte completa: duas instâncias animariam a mesma
janela e os testes do Genie falhariam.

`STEIN_DUMP_DIR=<pasta>` salva as capturas dos testes visuais.

## Última execução (local)

Windows 11 Pro build 26200, x64, dois monitores (1920×1080 + 1080×1920 em retrato), 100%:

- Core: **173/173** aprovados
- Platform/integração: **30/30** aprovados (~57 s)
- Dock: 118 quadros/s com 5,1% de um núcleo em movimento; 1,2% de um núcleo parado (processo de teste)

## Verificações manuais realizadas

- Bloco de Notas do Windows 11 e Microsoft Edge: minimizar/restaurar com efeito, janela termina
  visível e sem `WS_EX_LAYERED` residual.
- Bandeja ociosa 20 s: CPU 0,000%, 16 MB privados. Janela aberta: ~48 MB; após fechar: ~49 MB.
- Morte forçada do processo → próxima execução registrou e restaurou a animação do Windows.
- MSI: instalação por usuário, atalho, execução, desinstalação com o app aberto — o app foi
  encerrado de forma limpa, a animação restaurada, a entrada "Iniciar com o Windows", os arquivos,
  o atalho e o registro do produto removidos.
- ARM64: compila e empacota; **não executado** (sem hardware ARM64).
