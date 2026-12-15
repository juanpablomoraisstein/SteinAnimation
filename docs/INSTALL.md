# Instalação

## MSI (recomendado)

1. Baixe `GenieWindows-<versão>-x64.msi` (ou `-arm64.msi`) e, opcionalmente, confira o hash com o
   `SHA256SUMS-*.txt` da release:
   ```powershell
   Get-FileHash .\GenieWindows-1.0.0-x64.msi -Algorithm SHA256
   ```
2. Execute o MSI. É uma instalação **por usuário**: não pede administrador.
   - Pasta: `%LOCALAPPDATA%\Programs\GenieWindows`
   - Atalho: Menu Iniciar → *Genie Windows*
3. Como o instalador não é assinado digitalmente, o SmartScreen pode avisar
   ("O Windows protegeu o computador"). Verifique o hash antes de prosseguir.

Instalação silenciosa: `msiexec /i GenieWindows-1.0.0-x64.msi /qn`

## Desinstalação

*Configurações → Aplicativos → Aplicativos instalados → Genie Windows → Desinstalar*, ou
`msiexec /x GenieWindows-1.0.0-x64.msi /qn`.

O desinstalador encerra o Genie Windows se estiver rodando (restaurando a animação do Windows),
remove a entrada "Iniciar com o Windows", os arquivos e o atalho. **Mantém** suas configurações em
`%APPDATA%\GenieWindows` e o log em `%LOCALAPPDATA%\GenieWindows`; apague essas pastas se quiser.

## Portátil

Extraia `GenieWindows-<versão>-win-x64-portable.zip` em qualquer pasta e execute
`GenieWindows.exe`. Para encerrar: ícone da bandeja → *Sair* (ou `GenieWindows.exe --exit`).
Se ativar "Iniciar com o Windows" na versão portátil, desative antes de apagar a pasta.

## Argumentos

| Argumento | Efeito |
|---|---|
| `--tray` | Inicia sem abrir a janela (usado pela inicialização com o Windows) |
| `--exit` | Encerra a instância em execução de forma limpa |
| `--uninstall` | Igual a `--exit` e remove a entrada de inicialização (usado pelo MSI) |

Variáveis de ambiente: `GENIE_DEBUG_LOG=1` (log detalhado), `GENIE_HARDWARE_UI=1` (UI na GPU).
