# Contributing to Blox Code

Thanks for helping! English and Portuguese are both welcome. *(Em português mais abaixo.)*

## Reporting a problem

[Open an issue](https://github.com/singularityscripts-collab/blox-code/issues/new/choose) and say what you did, what
happened and what you expected. The log helps a lot: on Windows use **About → Save a report**, on Linux go to
**Settings**, which can also export a diagnostics zip. Have a look at it before you attach it, since it can include
folder names from your computer.

## Changing the code

1. Install the .NET 10 SDK and fork the repository.
2. Run the Windows app with `dotnet run --project windows`. The Linux app is in `linux/`.
3. Check your change. These work in temporary folders and don't touch your Blox Code or Roblox (the first one needs Windows):

   ```bash
   dotnet run --project bug-hunt
   ```

   ```bash
   dotnet run --project linux -- --self-test
   ```

4. Open a pull request that says what changes for the person using the app. GitHub builds and tests it on Windows,
   Ubuntu, Debian and Arch.

For a new feature, open an issue first, so nobody works on something that doesn't fit.

## What doesn't fit

Cheats and executors, macros and anti-AFK, ad blocking, anything that reads Roblox cookies or passwords, and anything
that gets around Roblox's security.

---

# Como contribuir

Pode escrever em português ou inglês.

- **Achou um problema?** [Abra uma issue](https://github.com/singularityscripts-collab/blox-code/issues/new/choose) dizendo
  o que você fez, o que aconteceu e o que esperava. O log ajuda muito: no Windows use **About → Save a report**, e no
  Linux em **Settings**, que também exporta um zip de diagnóstico. Dê uma olhada antes de anexar, porque ele pode ter
  nomes de pastas do seu computador.
- **Quer mudar o código?** Faça um fork, rode os dois testes acima e abra um pull request dizendo o que muda para quem
  usa. Para uma função nova, abra uma issue antes.
- **O que não entra:** cheats e executores, macros e anti-AFK, bloqueio de anúncios, qualquer coisa que leia cookies ou
  senhas do Roblox, e qualquer coisa que burle a segurança do Roblox.
