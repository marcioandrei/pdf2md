# PDF2MD v2.0.0 — Release Notes

**Data:** 23 de dezembro de 2026  
**Tag sugerida:** `v2.0.0`  
**Título sugerido no GitHub:** `PDF2MD v2.0.0 — Conversor moderno em lote de PDF para Markdown`  
**Autoria:** Prof. Dr Márcio Andrei Guimarães

---

## Destaques desta versão

O **PDF2MD v2.0.0** foi reconstruído do zero em **C# / .NET 9 / WPF** com arquitetura modular (`PDF2MD.Core`, `PDF2MD.App` e `PDF2MD.Tests`), visual moderno com **Modo Claro e Modo Escuro**, alto desempenho em livros extensos e integração completa com **Obsidian**, **Zotero**, **CrossRef** e **Ollama (IA de Visão local)**.

### Principais novidades e recursos

- **Interface moderna em WPF com temas:**
  - Alternância instantânea entre **Modo Claro** e **Modo Escuro** (com barra de título adaptativa no Windows 11 e controles customizados).
  - **Perfis rápidos (Presets):** *Zotero → Obsidian*, *Livro em capítulos*, *Leitura rápida*, *Leituras da semana* e suporte a perfis personalizados salvos em `config.json`.
  - **Progresso em tempo real:** barra de progresso e porcentagem individual por PDF (com página atual) e barra de progresso geral contínua do lote.
  - **Filtros por status** (*Todos*, *Convertidos*, *Erros / Avisos*, *🔒 Pede senha*), botão **Reconverter erros** e **Pré-visualização rápida** do Markdown sem gravar no disco.

- **Motor de conversão rápido, detalhado e econômico em memória:**
  - **Modo Rápido:** títulos, parágrafos, listas, duas colunas, limpeza de cabeçalhos/rodapés, hifenização preservando ênclises (*fazê-lo*, *dá-se*) e fórmulas em LaTeX.
  - **Modo Detalhado:** imagens embutidas (ignorando logotipos repetidos em ≥ 3 páginas), gráficos vetoriais, tabelas com grade/APA em Markdown (com opção de imagem), tabelas sem linhas (imagem + lista pesquisável), links clicáveis, notas de rodapé ligadas (`[^1]`) e fórmulas com imagem de conferência.
  - **Renderização otimizada de página única:** livros extensos com dezenas de figuras convertem em poucos segundos mantendo baixo consumo de RAM.

- **OCR multilíngue e anotações:**
  - Seleção de idioma entre os pacotes de OCR instalados no Windows (`Windows.Media.Ocr`, ex.: `pt-BR`, `en-US`).
  - Extração automática de **destaques e comentários** embutidos no PDF e da biblioteca do Zotero (`itemAnnotations`), formatados como citações ou *callouts* (`> [!quote]`) no Obsidian.

- **Obsidian, Zotero, CrossRef e IA de Visão (Ollama):**
  - **Obsidian:** `![[imagem]]` com prefixo único anti-colisão, pasta central de anexos, `#tags` e âncoras de página `^p-12`.
  - **Zotero:** leitura segura por cópia temporária somente leitura, seleção por biblioteca/coleção/subcoleções, nomeação por `CiteKey` ou `Autor (Ano) - Título` e proteção da pasta `Zotero\storage`.
  - **CrossRef (opcional):** enriquecimento automático da ficha YAML via DOI.
  - **IA de Visão local (opcional):** suporte a `qwen3-vl:8b`, `llama3.2-vision` e APIs compatíveis com OpenAI, com **arranque automático do Ollama**, detecção de modelos instalados, botão **Testar conexão** e limpeza automática de blocos `<think>` e cercas de código.

- **Automação e produtividade:**
  - **Saídas flexíveis:** um `.md` por PDF, **juntar todos** em um único `.md` ou **dividir em capítulos** (com índice e links *Anterior · Índice · Próximo*, preservando notas pessoais ao reconverter).
  - **Preservação de subpastas** ao salvar em outra pasta.
  - **Pasta vigiada** com bandeja do Windows e inicialização automática, **menu do botão direito** do Explorador (janela única), **PDFs com senha** (em memória), **linha de comando (`--cli`)** e **relatórios CSV** para Excel em português com retenção automática configurável.

---

## Requisitos do sistema

- **Windows 10** (versão 1809 ou superior) ou **Windows 11**, 64 bits.
- **Não requer instalação** do .NET (executável portátil autossuficiente).
- *(Opcional)* **Ollama** instalado localmente para uso de modelos de visão como `qwen3-vl:8b`.

---

## Arquivos do Release (Assets)

Anexe os dois arquivos abaixo ao publicar o release no GitHub:

| Arquivo | Tamanho | SHA-256 |
|---|---:|---|
| `PDF2MD.exe` *(em `dist\PDF2MD.exe`)* | 79,74 MB | `0E30C056325BE695935758338B6A09F7122A6F44D93817A59D66C0B5ACF95033` |
| `Manual_PDF2MD.pdf` *(em `docs\Manual_PDF2MD.pdf`)* | 1,49 MB | `B1863E400A412A6EE422A2991F219EFC20A2A181B8BB28A5358509888FCC8A28` |

### Verificação de integridade (PowerShell)

```powershell
Get-FileHash .\PDF2MD.exe -Algorithm SHA256
```

---

## Como usar

1. Baixe `PDF2MD.exe` (e opcionalmente `Manual_PDF2MD.pdf`).
2. Execute `PDF2MD.exe` com dois cliques (se o Windows SmartScreen exibir aviso por ser um executável sem certificado pago, clique em **Mais informações → Executar assim mesmo**).
3. Arraste seus PDFs ou pastas para a janela — ou clique em **Do Zotero...** — e pressione **Converter**.

---

## Qualidade e validação

- **11/11 testes automatizados** (`PDF2MD.Tests`) aprovados cobrindo conversão real, hifenização PT-BR, matemática LaTeX, ficha YAML/Obsidian, junção, divisão em capítulos, nomeação Zotero, relatórios CSV, PDFs corrompidos e limpeza de respostas de IA.
- Validado em livros acadêmicos extensos em modo detalhado (ex.: 95 páginas / 62 imagens em ~7 s; 31 páginas / 103 imagens em ~7,4 s).
