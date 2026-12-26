# Blox Code por dentro

Detalhes de cada sistema, da atualização automática e de como publicar uma versão.

## Nos dois sistemas

- **Tela inicial** como a do Bloxstrap: ao abrir o Blox Code, escolha **Launch Roblox** (com o
  preset gráfico, os mods e as flags atuais) ou **Configure Blox Code**. `-menu` abre direto as
  configurações.
- Visual **Midnight terminal** (quase preto com acento menta `#4ADE9A`) e **Daylight** (quase branco
  com menta `#077257`): superfícies chapadas com bordas finas, Inter no texto e JetBrains Mono nos
  títulos, rótulos e código (as duas vêm dentro do programa). Animações suaves, que dá para desligar.
- Os links `roblox://` voltam para o Blox Code sozinhos quando o Roblox oficial (ou o Sober, no
  Linux) os toma de volta numa atualização.
  Cole um link de jogo ou um place ID na Home e aperte Enter.
- **Preset gráfico** Auto / Lowest / Low / Medium / High, feito só com flags da
  [allowlist do Roblox](https://devforum.roblox.com/t/allowlist-for-local-client-configuration-via-fast-flags/3966569),
  com uma sugestão baseada na sua placa de vídeo e interruptores extras para ganhar FPS.
- Tela de launch com status ao vivo (`▖ … (12s · esc to cancel)`) e o Bit andando em cima da barra
  de progresso, digitando código e pulando quando o Roblox abre.
- **Fast Flag Editor** no estilo do Bloxstrap: Add new (nome único ou Import JSON colado/de arquivo),
  Delete selected, Export JSON, busca, validação de prefixo/valor, chave liga/desliga para booleanas
  e aviso nas flags que o Roblox ignora por estarem fora da allowlist.
- **Mods** sem fuçar pasta: os presets do Bloxstrap com um clique (cursor de 2006/2013, sons
  antigos do personagem, fundo antigo do editor de avatar e estilo de emoji) ou um arquivo seu
  (escolhido ou arrastado) para o cursor, os sons ou a fonte do jogo. **Reset** traz o original de
  volta. Para o resto, a pasta `Modifications`. Os arquivos dos presets são do
  [Bloxstrap](https://github.com/bloxstraplabs/bloxstrap) (MIT, licença em
  [shared/ModPresets](../shared/ModPresets)).
- Abre os links `roblox://` do navegador, instala sem pedir senha/admin e se atualiza sozinho
  por um feed assinado que funciona em qualquer hospedagem.
- Tema Sistema / Claro / Escuro.

## Windows

Baixe o `BloxCode.exe`, abra e clique em **Install**. Ele vai para `%LocalAppData%\BloxCode`, ganha
atalhos e uma entrada em Aplicativos, e passa a abrir os links do Roblox.

- Escolhe o espelho de CDN mais rápido, consulta a versão do canal e baixa os pacotes do
  `rbxPkgManifest`, com cache por MD5 (reaproveita o cache do Bloxstrap quando o hash bate).
- Extrai no mesmo layout do Bloxstrap em `%LocalAppData%\BloxCode\Versions\<versão>`, instala o
  WebView2 se faltar e limpa versões antigas.
- Presets de Fast Flags: fullscreen exclusivo, DPI, Rendering API (Direct3D 11 / Vulkan / OpenGL),
  MSAA, texturas. As flags vão para o `ClientAppSettings.json` do Roblox.
- Mods: tudo em `Modifications\` é copiado por cima do Roblox; os originais ficam guardados.
- Enquanto você joga: o jogo no seu status do Discord (Rich Presence) e um aviso com a localização
  do servidor. O Blox Code lê o log do Roblox em segundo plano e fecha junto com ele.
- Várias janelas do Roblox ao mesmo tempo (opcional), jogos recentes e tempo jogado na Home,
  perfis de Fast Flags, versão fixa do Roblox, limpeza de espaço, cor de destaque e ícone dos atalhos.
- Roblox Studio: baixado, atualizado e aberto pelo Blox Code, com as suas Fast Flags.
- **Optimize:** um clique sugere o que ajuda neste PC (preset gráfico, prioridade do Roblox, plano de
  energia durante o jogo…), mostra antes de aplicar e desfaz tudo com outro clique. Também aponta o que
  segura o PC, como memória cheia ou driver antigo. Sem admin, sem tocar no Roblox e sem prometer FPS.

O fluxo de atualização e launch foi obtido por engenharia reversa do Bloxstrap 2.11.4 com o REA MCP e
reescrito do zero em C#/WPF — veja [docs/REVERSE_ENGINEERING.md](REVERSE_ENGINEERING.md).

## Linux

Distros baseadas no **Arch** (Arch, CachyOS, EndeavourOS, Manjaro) e no **Debian/Ubuntu** (Ubuntu
22.04+, Linux Mint 21+, Pop!_OS, Zorin, Debian 12+). O Roblox para Windows não roda mais no Wine,
então o Blox Code usa o [Sober](https://sober.vinegarhq.org/), que roda a versão Android do Roblox
nativamente e se atualiza sozinho.

1. Baixe o `BloxCode-x86_64.AppImage`, deixe executável e abra:

   ```bash
   chmod +x BloxCode-x86_64.AppImage && ./BloxCode-x86_64.AppImage
   ```

2. Na tela inicial, clique em **Install** (vai para o menu de aplicativos, em `~/.local/bin/bloxcode`,
   e passa a abrir os links `roblox://`) e em **Install Sober** se ele ainda não estiver instalado.

O que muda em relação ao Windows:

- Fast Flags vão para o `config.json` do Sober, como valores JSON de verdade, assim que você muda.
- A tela **Mods** lista os cursores, sons, fontes e texturas do pacote do Roblox para você escolher o
  que trocar; os arquivos vão para o `asset_overlay` do Sober.
- A tela **Sober** explica as opções do próprio Sober (gráficos, OpenGL/Vulkan, HiDPI, Discord…) e
  tem botões para restaurá-lo.
- Avisa quando o driver da NVIDIA não bate com a extensão GL do Flatpak, e exporta um zip de
  diagnóstico em Settings.

Se o AppImage não abrir, falta o FUSE: `sudo pacman -S --needed fuse3` (Arch) ou
`sudo apt install fuse3` (Debian/Ubuntu); ou rode com `--appimage-extract-and-run`. O Sober precisa
do Flatpak (`sudo pacman -S flatpak` ou `sudo apt install flatpak`); o Blox Code mostra o comando
certo se ele faltar e nunca roda `sudo` sozinho. Detalhes em [docs/LINUX_PLAN.md](LINUX_PLAN.md);
roteiro de teste em [docs/LINUX_TESTING.md](LINUX_TESTING.md).

## Atualização automática

Toda vez que a cópia instalada abre (menu ou link do Roblox), ela lê o `latest.json` do feed de
atualização (no máximo 4 s). Se houver versão nova, baixa o arquivo do seu sistema, confere o
SHA-256, reinicia com `-upgrade`, se substitui e continua o que você tinha pedido (abrir o jogo, o
menu…). Mesmo fluxo do Bloxstrap. Dá para desligar em Settings.

O feed não depende de nenhum site:

- Os endereços ficam em `<UpdateFeeds>` no [Directory.Build.props](../Directory.Build.props), separados
  por `;`, e são tentados na ordem. Qualquer hospedagem de arquivos estáticos serve.
- O `latest.json` só vale se a assinatura em `latest.json.sig` (ECDSA P-256) bater com a chave
  pública em `<UpdatePublicKey>`. O arquivo baixado só roda se o SHA-256 bater com o do manifesto.
  Quem invadir uma hospedagem não consegue publicar um programa falso.
- Se um endereço de download falhar, o próximo da lista é tentado.

| | Windows | Linux |
| --- | --- | --- |
| Baixa | `BloxCode.exe` para `%TEMP%\BloxCode\Updates` | `BloxCode-x86_64.AppImage` para `~/.cache/bloxcode/updates` |
| Substitui | `%LocalAppData%\BloxCode\BloxCode.exe` | `~/.local/bin/bloxcode` |

## Desenvolvimento

Requer o .NET SDK 10.

```bash
dotnet run --project windows
```

```bash
dotnet publish windows/BloxCode.csproj -c Release -o dist
```

O publish gera um único `dist/BloxCode.exe` self-contained (não precisa de .NET instalado). O AppImage
do Linux é gerado no Linux (de preferência Ubuntu 22.04, a base mais antiga suportada):

```bash
bash linux/packaging/build-appimage.sh
```

Para mexer na versão Linux pelo Windows, rode o `BloxCode.Linux` com `BLOXCODE_LAYOUT=xdg` e um `HOME`
temporário (as pastas seguem o padrão do Linux dentro dele). `BloxCode --self-test` roda os testes
sem tela numa pasta temporária, em qualquer sistema.

**Idiomas (Windows).** O texto em inglês no código é a chave: `L.T("Cancel")`, `L.F($"Delete {name}?")` e, em
tabelas fixas, `L.K("Off")` (traduzido onde aparece). Os textos do XAML são trocados por `Localizer.Apply`. O
português fica em [shared/Languages/pt.json](../shared/Languages/pt.json); o que faltar lá aparece em inglês, e o
teste `I5` do `bug-hunt` acusa.

Argumentos: `-player [uri]`, `-menu`/`-settings`, `-uninstall [-quiet]`, `-nolaunch`, `-force`,
`-channel <nome>` (só Windows), `-noupdate`.

Para publicar uma versão:

1. Aumente `<Version>` no [Directory.Build.props](../Directory.Build.props) (é o mesmo número para os
   dois sistemas) e escreva a seção no [CHANGELOG.md](../CHANGELOG.md).
2. Faça commit e envie a tag `vX.Y.Z` para o GitHub. O [GitHub Actions](../.github/workflows/build.yml)
   compila o `.exe` e o `.AppImage`, testa o AppImage no Ubuntu, Debian e Arch e publica o release.
3. Baixe os dois arquivos do release e monte o feed assinado (a chave nunca sai do seu PC):

   ```bash
   node tools/release.js fetch-github --github singularityscripts-collab/blox-code
   node tools/release.js feed --github singularityscripts-collab/blox-code --exe dist/release/vX.Y.Z/BloxCode.exe --appimage dist/release/vX.Y.Z/BloxCode-x86_64.AppImage
   ```

4. Faça commit da pasta `updates/` e envie para o GitHub. É esse push que avisa as cópias instaladas.
   Confira com `node tools/release.js verify https://raw.githubusercontent.com/singularityscripts-collab/blox-code/main/updates/`.

Sem `--github`, a ferramenta monta uma pasta `dist/feed` para qualquer outra hospedagem estática (com
os arquivos ao lado do `latest.json`), que pode entrar como endereço extra em `<UpdateFeeds>`.

A chave de assinatura foi criada uma vez com `node tools/release.js keygen` e fica fora do repositório,
em `~/.bloxcode-release/update-signing-key.pem`. **Guarde uma cópia dela:** sem essa chave, as cópias
instaladas não aceitam mais nenhuma atualização.

```
windows/         Blox Code para Windows (WPF, BloxCode.csproj)
  Core/          Deployment, PackageManifest, Bootstrapper, Installer, ShellLink, Optimizer, PcInspector
  UI/            MainWindow (estilo Claude desktop), BootstrapperWindow, BitMascot, BlockSpinner
  UI/Pages/      Home, Fast Flags, Optimize, Mods, Appearance, Behaviour, About
linux/           Blox Code para Linux (Avalonia, BloxCode.Linux.csproj)
  Runtime/       Sober, SoberConfig, ModSync, ApkAssets, SoberLauncher
  Platform/      DesktopIntegration (.desktop, ícones, xdg-mime), Distro, Diagnostics, Proc
  UI/            MainWindow, LaunchWindow, BitMascot, páginas (incluindo Sober)
  SelfTest.cs    `--self-test`
  packaging/     AppRun, bloxcode.desktop, build-appimage.sh (gera o AppImage)
shared/          usado pelos dois (BloxCode.Core.csproj): Settings, Logger, Paths, Fast Flags, Updater
docs/            engenharia reversa do Bloxstrap, plano e roteiro de teste do Linux
tools/
  extract-bundle.js  extrai um .NET single-file bundle (usado no Bloxstrap.exe)
  make-icon.js       gera o ícone do Bit (.ico do Windows e PNGs do Linux)
  release.js         chave de assinatura, feed de atualização assinado e conferência
updates/         latest.json + latest.json.sig: o feed que as cópias instaladas leem
```

Fora do escopo por enquanto: abrir os links "Edit in Studio" do site pelo Blox Code.
