# Histórico de versões

## 1.3.3

- Corrigido: o aplicativo fixado na barra de tarefas perdia a logo (folha em branco) depois de uma
  atualização. Atalhos que já estavam assim são consertados ao abrir o aplicativo.

## 1.3.2

- Corrigido: ao **clicar** em um ícone ampliado da barra, ele aparecia quebrado, com o ícone pequeno
  misturado ao grande.

## 1.3.1

- Dock Magnification: os ícones ampliados agora usam o **ícone original de cada aplicativo em alta
  resolução**, em vez de ampliar a imagem de 24 px da barra. O logotipo do Iniciar é redesenhado.
- Contadores de notificação, a lupa da Pesquisa e as sombras têm contorno liso.
- Se o ícone original for diferente do que a barra mostra, a imagem da barra continua sendo usada.

## 1.3.0

- Efeito Genie desenhado pela **placa de vídeo**: bordas curvas e lisas, sem os degraus, e a janela
  entra na barra se dissolvendo em vez de terminar em um corte reto. Também ficou mais leve.
- Corrigido: em janelas grandes podia aparecer um vão horizontal no meio do efeito.
- Dock Magnification refeito: os ícones crescem **dentro da barra**, sem cobrir os aplicativos, sem
  levar junto a placa do botão e sem o ícone original aparecendo por trás. Imagem mais nítida e sombra.
- Nova opção "Bordas lisas com a placa de vídeo" (ligada por padrão). Em PCs sem suporte, o modo
  anterior por faixas é usado automaticamente.

## 1.2.0

- Novo: **Dock Magnification**. Os ícones da barra de tarefas crescem sob o cursor, em onda, em todos
  os monitores com barra. Seção própria nas configurações, com intensidade, raio de influência,
  velocidade e suavidade, e um interruptor independente do efeito Genie.
- Novo instalador único: `SteinAnimation-Setup.exe`. O MSI continua disponível.
- O menu da bandeja separa os dois efeitos ("Pausar efeito Genie" e "Dock Magnification").
- Corrigido: aplicar a personalização desfazia mudanças feitas antes em outras páginas (tema, exclusões).
- Corrigido: o conteúdo das páginas não era exposto a leitores de tela.

## 1.1.0

- O projeto passa a se chamar **Stein Animation** (antes, Genie Windows). O instalador substitui a
  versão antiga; as configurações e a opção "Iniciar com o Windows" são migradas.
- Bordas melhores durante o encolhimento: as faixas se concentram onde a curva é mais inclinada
  (em janela maximizada, o maior degrau caiu de 19 px para cerca de 11 px no padrão).
- Novo controle **Qualidade do efeito** (0–100%) e opção **Suavizar bordas**.
- Animação mais fluida em janelas grandes com a qualidade padrão.

## 1.0.0

- Primeira versão, com o nome Genie Windows.
