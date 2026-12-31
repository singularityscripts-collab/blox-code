# Testar o Blox Code no Linux

Roteiro para quem testa num PC com Linux (pensado para o CachyOS com GTX 1050, mas serve para
qualquer distro baseada no Arch ou no Debian/Ubuntu). Cada etapa diz o que fazer e o que deve
acontecer. Se algo sair diferente, pare ali e mande o diagnóstico (etapa 7).

## 0. Antes de começar

No terminal:

```bash
flatpak --version
```

- Se disser que o comando não existe: `sudo pacman -S flatpak` (Arch/CachyOS) ou
  `sudo apt install flatpak` (Ubuntu/Mint/Debian). Depois, saia e entre de novo na sessão.

NVIDIA (GTX 1050 é Pascal, precisa do driver legado da série 580):

```bash
cat /proc/driver/nvidia/version
flatpak list --runtime | grep -i nvidia
```

A versão do driver (ex.: `580.95.05`) deve aparecer também na extensão do Flatpak como
`nvidia-580-95-05`. Se não aparecer, rode `flatpak update`.

## 1. O AppImage abre

Baixe `BloxCode-x86_64.AppImage` do release (ou do artefato `linux` do GitHub Actions) e rode:

```bash
chmod +x BloxCode-x86_64.AppImage
./BloxCode-x86_64.AppImage --self-test
```

**Esperado:** uma lista de `ok` terminando em `all checks passed`. O teste roda numa pasta
temporária e não mexe em nada seu.

Depois abra normalmente:

```bash
./BloxCode-x86_64.AppImage
```

**Esperado:** a janela do Blox Code com o Bit. Ela segue o idioma do sistema: aqui os nomes estão em português.

- Se aparecer erro de FUSE: `sudo pacman -S --needed fuse3` ou `sudo apt install fuse3`. Para seguir
  sem isso: `./BloxCode-x86_64.AppImage --appimage-extract-and-run`.

## 2. Instalar

Na tela inicial, clique em **Instalar** no aviso "Instale o Blox Code".

**Esperado:** a mensagem "Instalado"; "Blox Code" aparece no menu de aplicativos com o ícone do Bit.
Pode apagar o AppImage baixado; a cópia instalada fica em `~/.local/bin/bloxcode`.

Feche e abra pelo menu de aplicativos para conferir.

## 3. Sober

- Sem o Sober: a tela inicial mostra **Instalar o Sober**. Clique, confirme e espere a barra (o
  primeiro download é grande). **Esperado:** "O Sober está instalado" e o aviso some.
- Com o Sober: a linha de baixo da janela mostra a versão do Sober e quantas Fast Flags e mods há.
- NVIDIA: se aparecer o aviso "O Sober pode rodar sem a sua placa NVIDIA", rode o `flatpak update` que
  ele mostra e clique em Início de novo.

## 4. Jogar

1. Clique em **Jogar Roblox**. **Esperado:** a tela de abertura com o Bit, "O Roblox
   está aberto", e o Sober abre. Na primeira vez o Sober pede login no Roblox.
2. Feche o Roblox. No site do Roblox, num navegador, clique em **Jogar** em algum jogo. **Esperado:**
   o navegador pergunta se pode abrir o link; o Blox Code mostra a tela de launch e o jogo abre.
3. Cole o link de um jogo (`https://www.roblox.com/games/...`) na caixa da tela inicial e aperte
   Enter. **Esperado:** entra direto nesse jogo.

## 5. Fast Flags e opções do Sober

1. Em **Gráficos**, escolha a qualidade Batata. Abra o Roblox. **Esperado:** sem grama
   e visivelmente mais simples. Volte para Auto.
2. Em **Gráficos → Editor de Fast Flags → Adicionar**, adicione `DFIntTaskSchedulerTargetFps` = `30`.
   Abra um jogo. **Esperado:** limite de 30 FPS (se a flag estiver na allowlist do Roblox). Apague a
   flag depois.
3. Em **Sober**, troque Gráficos para Desempenho e ligue "OpenGL no lugar do Vulkan". Abra o
   Roblox. **Esperado:** abre normalmente. Depois volte para Vulkan.
4. Confira o arquivo: `cat ~/.var/app/org.vinegarhq.Sober/config/sober/config.json`. **Esperado:**
   as flags dentro de `"fflags"` e as opções mudadas.

## 6. Mods

1. Em **Mods → Qualquer arquivo do Roblox**, filtre por **Cursores**, escolha `ArrowCursor.png` e clique em **Trocar...**.
   Escolha qualquer PNG pequeno. **Esperado:** aparece "Seus" ao lado do arquivo e "Aplicado no Sober".
2. Abra o Roblox. **Esperado:** o cursor trocado.
3. Clique em **Restaurar** e abra o Roblox de novo. **Esperado:** o cursor normal.

## 6b. Início, Estatísticas, perfis e backup

1. Jogue algo pelo Blox Code por uns minutos e feche. **Esperado:** o jogo aparece no **Início** e em **Estatísticas**,
   com o tempo.
2. No Início, clique com o botão direito no jogo e em **Fixar no Início**. **Esperado:** ele vai para o começo e fica lá.
   Colar o link de outro jogo mostra **Fixar no Início** embaixo da caixa.
3. No mesmo menu, **Escolher um servidor…**, e **Entrar** em um deles. **Esperado:** entra nesse servidor.
4. Em **Gráficos → Perfis**, salve um perfil, mude a qualidade e clique no perfil. **Esperado:** volta ao que era.
5. Em **Configurações → Fazer backup da sua configuração**, salve, mude algo e restaure. **Esperado:** tudo volta. Um backup feito
   no Windows também serve.

Se a janela de escolher arquivo não abrir, falta o `xdg-desktop-portal` (com o da sua área de trabalho, como
`xdg-desktop-portal-kde` ou `-gnome`).

## 7. Se algo der errado: diagnóstico

Em **Configurações → Salvar relatório**. Ele cria `BloxCode-diagnostics-<data>.zip` na sua pasta
pessoal (com versões, configurações e logs, sem senhas nem dados da conta) e abre a pasta. Mande o
zip junto com o que você fez e o que aconteceu.

## 8. Atualização (quando sair uma versão nova)

Abra o Blox Code pelo menu. **Esperado:** a tela "Atualizando o Blox Code", depois o menu com o
aviso "Atualizado para a vX".

## 9. Desinstalar

**Configurações → Desinstalar.** **Esperado:** some do menu de aplicativos; os links `roblox://`
voltam a abrir o Sober direto. O Sober e as configurações dele continuam.
