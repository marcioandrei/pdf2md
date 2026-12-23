# PDF2MD v2.0

Conversor moderno em lote de **PDF para Markdown** para Windows 10 (1809+) e Windows 11 (64 bits), desenvolvido em C# / .NET 9 / WPF com arquitetura modular (`PDF2MD.Core`, `PDF2MD.App`, `PDF2MD.Tests`).

## Recursos principais

- **Interface moderna em WPF** com **Modo Claro / Modo Escuro**, barra de título adaptativa no Windows 11, **Perfis rápidos (Presets)** salvos e **filtros por status** na fila.
- **Dois modos de conversão:**
  - **Rápida:** títulos, parágrafos, listas, duas colunas, limpeza de cabeçalhos/rodapés, hifenização preservando ênclises (*fazê-lo*, *dá-se*) e fórmulas em LaTeX.
  - **Detalhada:** imagens embutidas (ignorando logotipos repetidos), gráficos vetoriais, tabelas com linhas (Markdown + opção de imagem), tabelas sem linhas (imagem + texto em lista), links clicáveis, notas de rodapé ligadas (`[^1]`) e fórmulas em destaque com imagem de conferência.
- **OCR multilíngue nativo do Windows** (`Windows.Media.Ocr`) com seleção entre os idiomas instalados no sistema.
- **Extração de anotações e destaques** embutidos no PDF e da biblioteca do Zotero (`itemAnnotations`), formatados como citações ou *callouts* do Obsidian (`> [!quote]`).
- **Ficha bibliográfica YAML** (Zotero > XMP > 1ª página > PDF Info) + enriquecimento opcional via **CrossRef** por DOI.
- **IA de Visão opcional** (compatível com Ollama local ou OpenAI) para refinar tabelas sem linhas e fórmulas complexas.
- **Formato Obsidian:** `![[imagem]]` com prefixo único anti-colisão, `#tags` a partir das palavras-chave e âncoras de página `^p-12`.
- **Integração Zotero segura (somente leitura):** seleção de bibliotecas/coleções/subcoleções, nomeação por `CiteKey` ou `Autor (Ano) - Título` e proteção da pasta interna `Zotero\storage`.
- **Saídas flexíveis:** um `.md` por PDF, juntar todos num único `.md` ou dividir em capítulos com índice e navegação (`Anterior · Índice · Próximo`).
- **Pasta vigiada, bandeja do Windows, menu do botão direito do Explorador, PDFs com senha, pré-visualização rápida, linha de comando (`--cli`) e relatórios CSV com retenção automática.**

## Como compilar e publicar

```powershell
# Rodar testes
dotnet test PDF2MD.sln

# Gerar executável único em dist\PDF2MD.exe
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```
