# Compilação

## Requisitos

- Windows 10/11
- .NET SDK 9.0.300 ou posterior da linha 9.0 (`global.json`)
- Nada mais: o WiX Toolset 5 vem como pacote NuGet ao compilar o instalador

## Comandos

```powershell
dotnet build SteinAnimation.sln -c Release
dotnet test  SteinAnimation.sln -c Release
.\build-release.ps1 -Runtime win-x64      # publish + zip + MSI + Setup.exe em %TEMP%\stein-release\dist
.\build-release.ps1 -Runtime win-arm64
```

`build-release.ps1` publica de forma *self-contained* com ReadyToRun e chama
`installer\SteinAnimation.Installer.wixproj` (WiX v5, `HarvestDirectory` da pasta publicada) e depois
`installer\setup\SteinAnimation.Setup.wixproj`, que embrulha o MSI em um único `.exe`.

## Caminhos longos

O repositório usa `UseArtifactsOutput`. Se o clone estiver num caminho muito longo, passe um
diretório curto para os artefatos — as APIs do Windows Installer não aceitam caminhos acima de
`MAX_PATH`:

```powershell
.\build.local.ps1 -Target build              # usa %TEMP%\stein-art
.\build-release.ps1 -OutputRoot C:\gw        # saída do release
```

## Estrutura

```
src/SteinAnimation.Core        lógica pura (net9.0)
src/SteinAnimation.Platform    Win32/DWM
src/SteinAnimation.Engine      motor de animação
src/SteinAnimation.App         aplicativo WPF (SteinAnimation.exe)
tests/SteinAnimation.Core.Tests       testes unitários
tests/SteinAnimation.Platform.Tests   integração, desempenho e estabilidade (precisa de área de trabalho)
tests/SteinAnimation.TestTarget       janela auxiliar usada nos testes de integração
installer/                   MSI (WiX v5); setup/ gera o SteinAnimation-Setup.exe
assets/                      ícone (make-icon.ps1 gera o .ico)
```
