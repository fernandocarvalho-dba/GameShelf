# GameShelf

Uma "prateleira" de jogos para a área de trabalho do Windows, alimentada pela biblioteca do [Playnite](https://playnite.link), e um pacote com os plugins que a acompanham.

| Pasta | O que é | Obrigatório? |
|---|---|---|
| `GameShelf.Widget` | O widget (`GameShelf.exe`), um programa independente em WPF | — |
| `GameShelf.Plugin` | Plugin *Game Shelf Exporter*: entrega a biblioteca do Playnite ao widget | Sim, para ver sua biblioteca |
| `SteamSlideshow` | Plugin *Steam Slideshow*: imagens, vídeos e preços da Steam dentro do Playnite | Não, é independente do widget |

## O widget

- Janela sem borda e com fundo translúcido, na camada da área de trabalho.
- Ícones em prateleiras, com painel de capa, plataforma, gênero, desenvolvedor, tempo jogado, nota e descrição.
- Arraste atalhos (`.lnk`, `.url`) ou executáveis para adicionar jogos. Eles são vinculados automaticamente ao jogo correspondente no Playnite.
- Clique direito num jogo adicionado: **Buscar jogo…** (na biblioteca do Playnite ou na Steam) ou remover.
- Alterna entre a coleção inteira e somente os seus atalhos.
- Ícone na bandeja com a lista de jogos, ordenação e outras opções.

## Instalação

Requisitos: Windows 10 ou 11 (64 bits) e Playnite 10.

1. Baixe o zip da [última versão](../../releases/latest) e extraia.
2. Com o Playnite fechado, copie as pastas de `Extensions\` para a pasta `Extensions` do seu Playnite.
3. Abra o Playnite uma vez, para o plugin exportar a biblioteca.
4. Execute `GameShelf.exe`.

Para abrir junto com o Windows, pressione `Win+R`, digite `shell:startup` e crie ali um atalho para o `GameShelf.exe`.

## Onde ficam os dados

Em `%LOCALAPPDATA%\GameShelf` (biblioteca exportada, atalhos, ícones, capas e configurações).

**Modo portátil:** se existir uma pasta `data` ao lado do `GameShelf.exe`, ela é usada no lugar. O plugin também grava a biblioteca em `<Playnite>\GameShelf\data`, quando essa pasta existe.

## Steam Slideshow

- Baixa screenshots da Steam para os jogos da biblioteca. **Isso começa sozinho, em segundo plano, quando o Playnite abre.**
- Botões na barra lateral: AppID da Steam, links faltantes, duplicados, tamanho pelo arquivo ISO, valor da coleção (Steam, com GOG como alternativa) e importação de sistemas do RetroBat.
- Alguns desses botões alteram a biblioteca (links, tags, tamanho de instalação, jogos importados). Faça um backup no Playnite antes de usá-los.
- No modo tela cheia com controle: LT/RT trocam a imagem, R3 amplia e B fecha.

Os elementos visuais só aparecem em temas que os incluam. Para usá-los num tema, adicione `ContentControl` com um destes nomes:

```xml
<ContentControl x:Name="SteamSlideshow_SlideshowBackground" />
<ContentControl x:Name="SteamSlideshow_SlideshowThumbnails" />
<ContentControl x:Name="SteamSlideshow_ScreenshotPanel" />
<ContentControl x:Name="SteamSlideshow_TrailerButton" />
<ContentControl x:Name="SteamSlideshow_Price" />
<ContentControl x:Name="SteamSlideshow_IsoName" />
```

## Compilar

Com o SDK do .NET 8 ou mais novo (o Playnite não precisa estar instalado):

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

O resultado fica em `dist\`.

## Limitações

- `Win+D` (mostrar área de trabalho) esconde o widget, como qualquer janela.
- A interface está em português.

## Licença

[MIT](LICENSE). Projeto pessoal, sem vínculo com Playnite, Valve/Steam ou GOG.
