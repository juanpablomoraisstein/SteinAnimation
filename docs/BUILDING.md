# Compilação

## Requisitos

- Windows 10/11
- .NET SDK 9.0.300 ou posterior da linha 9.0 (`global.json`)
- Nada mais: o WiX Toolset 5 vem como pacote NuGet ao compilar o instalador

## Comandos

```powershell
dotnet build GenieWindows.sln -c Release
dotnet test  GenieWindows.sln -c Release
.\build-release.ps1 -Runtime win-x64      # publish + zip + MSI em %TEMP%\gw-release\dist
.\build-release.ps1 -Runtime win-arm64
```

`build-release.ps1` publica de forma *self-contained* com ReadyToRun e chama
`installer\GenieWindows.Installer.wixproj` (WiX v5, `HarvestDirectory` da pasta publicada).

## Caminhos longos

O repositório usa `UseArtifactsOutput`. Se o clone estiver num caminho muito longo, passe um
diretório curto para os artefatos — as APIs do Windows Installer não aceitam caminhos acima de
`MAX_PATH`:

```powershell
.\build.local.ps1 -Target build              # usa %TEMP%\gw-art
.\build-release.ps1 -OutputRoot C:\gw        # saída do release
```

## Estrutura

```
src/GenieWindows.Core        lógica pura (net9.0)
src/GenieWindows.Platform    Win32/DWM
src/GenieWindows.Engine      motor de animação
src/GenieWindows.App         aplicativo WPF (GenieWindows.exe)
tests/GenieWindows.Core.Tests       testes unitários
tests/GenieWindows.Platform.Tests   integração, desempenho e estabilidade (precisa de área de trabalho)
tests/GenieWindows.TestTarget       janela auxiliar usada nos testes de integração
installer/                   MSI (WiX v5)
assets/                      ícone (make-icon.ps1 gera o .ico)
```
