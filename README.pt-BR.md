<p align="center"><img src="docs/icon.png" width="96" alt="Bit, o mascote do Blox Code"></p>

<h1 align="center">Blox Code</h1>

<p align="center">
  Um launcher de Roblox de código aberto para <b>Windows</b> e <b>Linux</b>.<br>
  Presets gráficos, Fast Flags, mods e otimização com um clique, e três estilos para escolher.
</p>

<p align="center">
  <a href="https://github.com/singularityscripts-collab/blox-code/releases/latest"><img src="https://img.shields.io/github/v/release/singularityscripts-collab/blox-code?label=vers%C3%A3o&color=4ADE9A" alt="Versão mais recente"></a>
  <a href="https://github.com/singularityscripts-collab/blox-code/actions/workflows/build.yml"><img src="https://github.com/singularityscripts-collab/blox-code/actions/workflows/build.yml/badge.svg?branch=main" alt="Estado da compilação"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/singularityscripts-collab/blox-code" alt="Licença MIT"></a>
</p>

<p align="center"><a href="README.md">English</a> · <b>Português</b></p>

<p align="center"><img src="docs/images/launch.gif" width="560" alt="A janela de abertura: o Bit é montado peça por peça enquanto o Roblox baixa"></p>

## Baixar

| Sistema | Arquivo | Como o Roblox roda |
| --- | --- | --- |
| **Windows** 10/11 | [**BloxCode.exe**](https://github.com/singularityscripts-collab/blox-code/releases/latest/download/BloxCode.exe) | O Blox Code baixa e abre o Roblox para Windows |
| **Linux** (Arch, CachyOS, Manjaro, Ubuntu, Mint, Debian…) | [**BloxCode-x86_64.AppImage**](https://github.com/singularityscripts-collab/blox-code/releases/latest/download/BloxCode-x86_64.AppImage) | Pelo [Sober](https://sober.vinegarhq.org/), que o Blox Code instala para você |

Não precisa de admin. O que mudou em cada versão está no [log de atualizações](CHANGELOG.md).

> **Apareceu "O Windows protegeu o computador"?** O `BloxCode.exe` ainda não tem assinatura de código, então o
> SmartScreen não o conhece. Clique em **Mais informações → Executar mesmo assim**. Veja a
> [política de assinatura](#política-de-assinatura).

## O que ele faz

O app está em português e em inglês (muda em Aparência → Idioma).

### Três estilos

Como a folha de instruções de um brinquedo de encaixar, como uma fase de jogo em pixel, ou como a virada do ano
na praia, com fogos e alguns segredos para achar. Troque em **Aparência → Estilo**; todos têm versão clara e escura.

<p align="center">
  <img src="docs/images/home.pt.png" width="410" alt="O Início no Manual de montar: 1, escolha o jogo; 2, jogue">
  <img src="docs/images/home-level.pt.png" width="410" alt="O Início na Fase do Bit: o Bit, uma placa de Jogar e os jogos em ilhas no céu">
  <img src="docs/images/home-newyear.pt.png" width="410" alt="O Início na Virada do Ano: lua cheia, fogos, o Pão de Açúcar e o Bit de chapéu de festa, com a contagem para 2027">
</p>

### Otimiza para o seu PC (Windows)

Escolha um objetivo (Recomendado, FPS máximo, PC batata ou Bateria) e um clique sugere o que ajuda no seu
hardware, mostra cada mudança antes de aplicar e desfaz tudo com outro clique. Ele aponta o que segura o PC,
como memória cheia ou driver de vídeo antigo, e depois do jogo diz se o limite foi a placa de vídeo, o
processador ou a memória. **Medir FPS** conta os quadros de verdade do jogo, para você conferir se a mudança
ajudou em vez de acreditar na gente. Sem admin.

<p align="center"><img src="docs/images/optimize.pt.png" width="760" alt="A página Otimizar com a lista de mudanças, cada uma com uma caixa de marcar"></p>

### Gráficos e Fast Flags

Auto, Batata, Mínimo, Baixo, Médio e Alto, feitos só com flags da
[allowlist do Roblox](https://devforum.roblox.com/t/allowlist-for-local-client-configuration-via-fast-flags/3966569).
O editor adiciona, importa, exporta, busca e confere flags, e avisa quais o Roblox ignora. Dá para salvar
conjuntos como perfis.

<p align="center"><img src="docs/images/flags.pt.png" width="760" alt="A página Gráficos com as qualidades e uma sugestão para a placa de vídeo"></p>

### Mods sem fuçar pasta

Cursores antigos, sons antigos do personagem e estilos de emoji com um clique, ou o seu próprio cursor, sons e
fonte. **Restaurar** traz os originais de volta.

<p align="center"><img src="docs/images/mods.pt.png" width="760" alt="A página Mods com presets de cursor, som e emoji"></p>

### Ferramentas para a hora de jogar

Descubra se o problema é a sua internet ou o Roblox, entenda por que caiu, crie cronômetros e notas para cada jogo e
saiba quando seus jogos mudaram. No Windows, tem também uma barrinha com a hora e como está o PC, teste de microfone,
volume só do Roblox e um jeito de deixar um guia por cima do jogo. Nada disso entra no Roblox nem joga por você.

No Windows, a mesma aba baixa dois programas à parte: o **Blox Turbo**, que deixa o PC mais leve, e o **Blox Contas**, que
guarda várias contas. Abrir várias contas ao mesmo tempo vai contra as regras do Roblox e pode dar banimento; vem desligado.

### E também

| | Windows | Linux |
| --- | :---: | :---: |
| Abre os links `roblox://` do navegador | ✓ | ✓ |
| Se atualiza sozinho pelos releases deste repositório | ✓ | ✓ |
| Jogos recentes e fixados, tempo jogado | ✓ | ✓ |
| Escolher o servidor, salvar perfis de Fast Flags | ✓ | ✓ |
| Mostra onde fica o servidor quando você entra | ✓ | ✓ |
| Status no Discord (Rich Presence) | ✓ | pelo Sober |
| Várias janelas, versão fixa do Roblox | ✓ | |
| Roblox Studio | ✓ | |
| Opções do próprio Sober, explicadas | | ✓ |
| Backup de configurações, flags, perfis e mods num arquivo só | ✓ | ✓ |
| Temas escuro e claro | ✓ | ✓ |
| Interface em português e inglês | ✓ | ✓ |

## Instalar

**Windows:** abra o `BloxCode.exe` e clique em **Instalar**. Ele vai para `%LocalAppData%\BloxCode`, ganha atalhos
e uma entrada em Aplicativos, e passa a abrir os links do Roblox. Para remover, use Configurações →
Aplicativos. Sem instalar também funciona, como cópia portátil, que não se atualiza sozinha.

**Linux:** deixe o AppImage executável e abra:

```bash
chmod +x BloxCode-x86_64.AppImage && ./BloxCode-x86_64.AppImage
```

Depois clique em **Instalar**, e em **Instalar o Sober** se ainda não tiver. Se o AppImage não abrir, falta o FUSE:
`sudo pacman -S --needed fuse3` (Arch) ou `sudo apt install fuse3` (Debian/Ubuntu), ou rode com
`--appimage-extract-and-run`. O Sober precisa do Flatpak.

## Perguntas

**O Roblox permite?** O Blox Code é um projeto de fã, sem afiliação com o Roblox. Os presets só usam Fast
Flags da allowlist do próprio Roblox. Trocar arquivos do Roblox (mods), abrir várias janelas e fixar uma versão antiga vão contra o
[aviso do Roblox sobre launchers de terceiros](https://devforum.roblox.com/t/5027773); tudo isso vem desligado, e usar é
escolha sua.

**Ele coleta alguma coisa?** Não tem conta, anúncio, análise de uso nem telemetria. Veja [Privacy](README.md#privacy)
(em inglês).

**Deu problema?** [Abra uma issue](https://github.com/singularityscripts-collab/blox-code/issues/new/choose), em português
ou inglês.

## Compilar e contribuir

Precisa do SDK do .NET 10.

```bash
dotnet run --project windows
```

```bash
dotnet publish windows/BloxCode.csproj -c Release -o dist
```

O AppImage é gerado no Linux com `bash linux/packaging/build-appimage.sh`. Comece pelo
[CONTRIBUTING.md](CONTRIBUTING.md). Como o projeto é organizado e como sai uma versão está em
[docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

Se gostou do Blox Code, uma estrela ajuda outras pessoas a encontrarem.

## Política de assinatura

O `BloxCode.exe` ainda não tem certificado de assinatura de código, por isso o aviso do SmartScreen na primeira vez.

- **As atualizações** vêm por HTTPS do último release daqui e só são instaladas se o tamanho e o SHA-256 baterem com
  os que o GitHub registrou quando o release foi publicado.
- **De onde vêm os arquivos:** só dos releases
  [deste repositório](https://github.com/singularityscripts-collab/blox-code/releases), compilados pelo
  [GitHub Actions](.github/workflows/build.yml) a partir deste código.
- **Mantenedor, revisor e quem aprova cada release:** [singularityscripts-collab](https://github.com/singularityscripts-collab)
- **Mudanças no sistema:** o instalador avisa o que vai fazer antes de fazer (a pasta em `%LocalAppData%\BloxCode`,
  atalhos no menu Iniciar e na área de trabalho, links `roblox://` e uma entrada em Aplicativos). Para desinstalar,
  use Configurações → Aplicativos ou a página Configurações do app.

## Créditos

Projeto de fã, sob a licença [MIT](LICENSE), sem afiliação com Roblox Corporation, Anthropic, a equipe do Bloxstrap, o
MultiBloxy (Zgoly) ou a VinegarHQ (Sober). O fluxo de atualização e abertura foi estudado no Bloxstrap 2.11.4 e o jeito de
abrir várias janelas no MultiBloxy; os dois foram reescritos do zero (veja
[docs/REVERSE_ENGINEERING.md](docs/REVERSE_ENGINEERING.md)). Os arquivos dos presets de mods vêm do
[Bloxstrap](https://github.com/bloxstraplabs/bloxstrap) (MIT, licença em [shared/ModPresets](shared/ModPresets)). As fontes
[Archivo](https://github.com/Omnibus-Type/Archivo), [Jersey](https://github.com/scfried/soft-type-jersey),
[Rubik](https://github.com/googlefonts/rubik), [Inter](https://github.com/rsms/inter) e
[JetBrains Mono](https://github.com/JetBrains/JetBrainsMono) usam a SIL Open Font License 1.1 (licenças em [shared/Fonts](shared/Fonts)).
