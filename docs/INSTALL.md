# Instalação

## Instalador (recomendado)

1. Baixe `SteinAnimation-Setup.exe` (em ARM64, `SteinAnimation-Setup-arm64.exe`) e, opcionalmente, confira o hash com o
   `SHA256SUMS-*.txt` da release:
   ```powershell
   Get-FileHash .\SteinAnimation-Setup.exe -Algorithm SHA256
   ```
2. Execute, aceite a licença e clique em *Instalar*. É uma instalação **por usuário**: não pede administrador.
   - Pasta: `%LOCALAPPDATA%\Programs\SteinAnimation`
   - Atalho: Menu Iniciar → *Stein Animation*
3. Como o instalador não é assinado digitalmente, o SmartScreen pode avisar
   ("O Windows protegeu o computador"). Verifique o hash antes de prosseguir.

Instalar por cima de uma versão anterior atualiza o programa e mantém as configurações.

Instalação silenciosa: `SteinAnimation-Setup.exe /quiet`

## MSI

Para quem prefere o pacote puro: `SteinAnimation-<versão>-x64.msi` (ou `-arm64.msi`). Silencioso:
`msiexec /i SteinAnimation-1.3.1-x64.msi /qn`. Use um ou outro, não os dois.

## Desinstalação

*Configurações → Aplicativos → Aplicativos instalados → Stein Animation → Desinstalar*, ou
`SteinAnimation-Setup.exe /uninstall /quiet` (pelo MSI: `msiexec /x SteinAnimation-1.3.1-x64.msi /qn`).

O desinstalador encerra o Stein Animation se estiver rodando (restaurando a animação do Windows),
remove a entrada "Iniciar com o Windows", os arquivos e o atalho. **Mantém** suas configurações em
`%APPDATA%\SteinAnimation` e o log em `%LOCALAPPDATA%\SteinAnimation`; apague essas pastas se quiser.

## Portátil

Extraia `SteinAnimation-<versão>-win-x64-portable.zip` em qualquer pasta e execute
`SteinAnimation.exe`. Para encerrar: ícone da bandeja → *Sair* (ou `SteinAnimation.exe --exit`).
Se ativar "Iniciar com o Windows" na versão portátil, desative antes de apagar a pasta.

## Argumentos

| Argumento | Efeito |
|---|---|
| `--tray` | Inicia sem abrir a janela (usado pela inicialização com o Windows) |
| `--exit` | Encerra a instância em execução de forma limpa |
| `--uninstall` | Igual a `--exit` e remove a entrada de inicialização (usado pelo MSI) |

Variáveis de ambiente: `STEIN_DEBUG_LOG=1` (log detalhado), `STEIN_HARDWARE_UI=1` (UI na GPU).
