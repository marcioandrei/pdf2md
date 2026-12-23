# Manual de Uso — PDF2MD v2.0

**Conversor moderno em lote de PDF para Markdown**  
Autoria: Prof. Dr Márcio Andrei Guimarães · Versão 2.0.0 · Dezembro de 2026

---

## 1. Visão geral

O **PDF2MD** converte arquivos PDF — digitais ou escaneados — em documentos **Markdown (`.md`)** limpos, estruturados e prontos para uso no **Obsidian**, **Zotero**, **VS Code**, **Pandoc** ou qualquer editor de texto. Todo o processamento principal ocorre localmente no seu computador, sem necessidade de internet e sem alterar os arquivos PDF originais.

| Característica | Detalhe |
|---|---|
| **Sistema operacional** | Windows 10 (versão 1809 ou superior) ou Windows 11, 64 bits |
| **Instalação** | Nenhuma — executável único portátil (`dist\PDF2MD.exe`) |
| **Tecnologia** | C#, .NET 9, WPF, PdfPig, `Windows.Data.Pdf`, `Windows.Media.Ocr`, SQLite |
| **Privacidade** | 100% offline por padrão (CrossRef e IA de Visão são opcionais) |
| **Desempenho** | Processamento paralelo com renderização otimizada de página única |
| **Interface** | Visual moderno em WPF com **Modo Claro** e **Modo Escuro** |

### Principais recursos

- **Conversão em lote** com barra de progresso individual (por página e porcentagem) e barra de progresso geral contínua.
- **Dois modos de conversão:** **Rápida** (texto e fórmulas) e **Detalhada** (imagens, gráficos vetoriais, tabelas, links clicáveis, notas de rodapé ligadas e fórmulas com imagem de conferência).
- **OCR multilíngue nativo do Windows:** escolhe entre os pacotes de idioma instalados no sistema (`pt-BR`, `en-US`, etc.) para ler páginas digitalizadas.
- **Extração de anotações e destaques:** recupera grifos e comentários embutidos no PDF e da tabela `itemAnnotations` do Zotero (formatados como *callouts* `> [!quote]` no Obsidian).
- **Ficha bibliográfica YAML:** preenchida automaticamente por ordem de confiança (Zotero > metadados XMP > 1ª página > propriedades do PDF), com enriquecimento opcional via **CrossRef** por DOI.
- **IA de Visão opcional (Ollama / OpenAI):** refina tabelas sem linhas e fórmulas complexas usando modelos locais como `qwen3-vl:8b`, com arranque automático do Ollama e botão **Testar conexão**.
- **Perfis rápidos (Presets):** troque com um clique entre fluxos como *Zotero → Obsidian*, *Livro em capítulos*, *Leitura rápida* ou *Leituras da semana*.
- **Automação completa:** pasta vigiada com bandeja do Windows, menu do botão direito no Explorador de Arquivos, linha de comando (`--cli`) e relatórios CSV prontos para o Excel em português.

---

## 2. Interface principal e temas

A janela do **PDF2MD** é organizada em duas colunas: à esquerda, os **Perfis rápidos** e cinco abas compactas de configuração; à direita, a **fila de conversão** com filtros por status, barra de ferramentas e indicadores em tempo real.

![Interface principal do PDF2MD no Modo Claro com progresso individual por arquivo e progresso geral](imagens/01_visao_geral_claro.png)

### Componentes da tela

1. **Cabeçalho:** logotipo, versão (`v2.0`) e botões de acesso rápido para **Menu Windows**, **Relatórios**, alternância de **Modo Escuro / Modo Claro** e **Sobre**.
2. **Perfis rápidos (Presets):** permite aplicar um conjunto pronto de opções ou salvar seus próprios perfis personalizados.
3. **Abas de configuração:** *Conversão*, *Destino*, *Obsidian & Zotero*, *Pasta vigiada* e *DOI & IA*.
4. **Barra da fila:** **+ Adicionar PDFs...** (`Ctrl+O`), **Do Zotero...**, **Prévia**, **Subir / Descer** (`Alt+↑` / `Alt+↓`), **Remover** (`Delete`) e **Limpar**.
5. **Filtros de status:** *Todos*, *Convertidos*, *Erros / Avisos*, *🔒 Pede senha* e o botão contextual **Reconverter erros**.
6. **Rodapé de controle:** barra de progresso geral com porcentagem, resumo do lote, link **Abrir relatório CSV** e os botões **Parar** (`Esc`) e **Converter** (ou **Converter e juntar**).

### Modo Escuro nativo

O botão **Modo Escuro** (no canto superior direito) alterna toda a interface — incluindo caixas de seleção, menus, tabela e barra de título do Windows 11 — e memoriza a preferência em `%APPDATA%\PDF2MD\config.json`.

![Interface principal do PDF2MD no Modo Escuro](imagens/02_modo_escuro.png)

### Legenda das cores de status

| Ícone e cor | Situação |
|---|---|
| **✓ Verde** | Convertido com sucesso (mostra páginas, imagens, tabelas, OCR e anotações) |
| **⟳ Azul** | Convertendo agora, com porcentagem, página atual e mini barra de progresso |
| **⚠ / 🔒 Laranja** | Aviso (sem texto / só imagens) ou PDF protegido que pede senha |
| **✕ Vermelho** | Erro (arquivo danificado ou sem permissão no destino) |
| **• / ↷ Cinza** | Na fila, pulado (`.md` já existente) ou interrompido pelo usuário |

---

## 3. Primeiros passos

1. Abra o `PDF2MD.exe` com dois cliques.
2. Adicione os arquivos PDF de qualquer uma destas formas:
   - arraste arquivos ou pastas inteiras para a janela (pastas incluem subpastas);
   - clique em **+ Adicionar PDFs...** (`Ctrl+O`);
   - clique em **Do Zotero...** para importar uma coleção da sua biblioteca.
3. Escolha um **Perfil rápido** ou ajuste as opções nas abas à esquerda.
4. Opcionalmente, selecione um item e clique em **Prévia** para inspecionar o Markdown das primeiras páginas sem gravar nada no disco.
5. Clique em **Converter** e acompanhe o progresso individual e geral.
6. Dê dois cliques sobre qualquer linha convertida para abrir o `.md` no editor padrão, ou use o botão direito para **Abrir pasta do Markdown**.

> **Dica:** O botão **Parar** (`Esc`) interrompe o lote imediatamente sem apagar a lista e sem deixar arquivos `.md` pela metade (a gravação é sempre atômica via arquivo temporário). Clicar em **Converter** novamente retoma apenas os itens pendentes.

---

## 4. Modos de conversão e extração

Na aba **Conversão**, escolha entre **Rápida** e **Detalhada** e ative os recursos desejados:

| Recurso | Rápida | Detalhada |
|---|---|---|
| Títulos (`#`, `##`), parágrafos, listas, negrito, itálico e código | Sim | Sim |
| Leitura correta de texto em duas colunas | Sim | Sim |
| Remoção de cabeçalhos, rodapés e números de página soltos | Sim | Sim |
| União de palavras hifenizadas preservando ênclises (*fazê-lo*, *dá-se*) | Sim | Sim |
| Fórmulas matemáticas em LaTeX (`$...$` e `$$...$$`) | Sim | Sim + imagem de conferência |
| Notas de rodapé | Bloco após o parágrafo | Ligadas (`[^1]` e `[^1]: ...`) |
| Sobrescrito e subscrito | Unicode (`²`, `₂`) | HTML (`<sup>`, `<sub>`) |
| Imagens embutidas (descartando logotipos repetidos em ≥ 3 páginas) | Não | Sim |
| Gráficos e diagramas vetoriais recortados com rótulos | Não | Sim |
| Tabelas com grade ou padrão APA | Texto | Tabela Markdown (+ imagem opcional) |
| Tabelas sem linhas (colunas por espaços) | Texto | Imagem recortada + lista pesquisável |
| Links clicáveis (`[texto](url)`) | Não | Sim |

### Opções da aba Conversão

- **Ler páginas digitalizadas (OCR do Windows):** ativa o reconhecimento óptico nativo (`Windows.Media.Ocr`) em páginas que são apenas imagem. Use o seletor **Idioma OCR** para escolher entre os idiomas instalados no Windows (por exemplo, `pt-BR` para textos em português ou `en-US` para artigos em inglês).
- **Marcar as páginas para citação:** insere `[p. 12]` (ou romanos como `[p. iv]`) no início de cada página usando o número impresso; quando não houver numeração impressa, grava `[p. 2 do PDF]`.
- **Ficha bibliográfica YAML no topo:** inclui título, autores, ano, revista, volume, número, páginas, DOI, URL, palavras-chave e data da conversão.
- **Extrair anotações e destaques:** cria ao final do `.md` a seção `## Anotações e Destaques` reunindo grifos e comentários do PDF e do Zotero.
- **Tabelas Markdown também como imagem (detalhada):** além da tabela editável em Markdown, salva o recorte original da tabela para conferência visual.

---

## 5. Destino, junção e divisão em capítulos

A aba **Destino** controla onde os arquivos são salvos, como são organizados e o que fazer quando o `.md` já existe.

![Aba Destino com opções de pasta, subpastas, organização dos arquivos e conflito](imagens/03_aba_destino.png)

### Pasta de destino
- **Mesma pasta do PDF original:** grava `artigo.md` e `artigo_imagens\` ao lado do PDF.
- **Outra pasta:** envia todos os `.md` para o diretório escolhido. Marque **Manter estrutura de subpastas no destino** para espelhar a árvore de pastas original ao arrastar diretórios grandes.

### Organização dos arquivos `.md`
1. **Um `.md` para cada PDF (padrão):** gera um arquivo por documento.
2. **Juntar todos os PDFs da lista num único `.md`:** o botão principal passa a ser **Converter e juntar**. Os documentos entram na ordem da lista (ajustável com `Alt+↑` / `Alt+↓`), cada PDF vira um título `#`, as seções internas descem automaticamente para `##`, e notas de rodapé (`[^2-1]`) e âncoras (`^d2-p-12`) recebem prefixo numérico para nunca colidirem.
3. **Um `.md` por capítulo:** cria uma pasta com o nome do livro contendo o índice (`livro.md`), um arquivo numerado por capítulo (`01 - Introdução.md`, `02 - Método.md`...) com links **← Anterior · Índice · Próximo →** e a pasta de imagens. Ao reconverter, apenas os capítulos listados no índice anterior são substituídos — suas anotações pessoais na mesma pasta permanecem intactas.

### Se o arquivo `.md` já existir
- **Substituir o arquivo:** refaz o `.md` e limpa apenas as imagens antigas daquele documento.
- **Pular este PDF:** protege notas que você já editou à mão e acelera a retomada de lotes grandes.
- **Criar outro arquivo:** mantém o original e grava `nome (2).md`.

---

## 6. Integração com Obsidian e Zotero

A aba **Obsidian & Zotero** adapta o Markdown ao fluxo acadêmico de gestão de conhecimento.

![Aba Obsidian & Zotero com pasta de anexos, prefixo anti-colisão e nomeação por CiteKey](imagens/04_aba_obsidian_zotero.png)

### Formato Obsidian
- **Links de imagem em wikilink:** grava `![[artigo-4b9d - p002 - imagem 1.png]]` em vez de caminhos relativos, permitindo mover notas pelo cofre sem quebrar imagens.
- **Prefixo único anti-colisão:** inclui o `CiteKey` do Zotero ou um identificador curto de 4 caracteres no nome da imagem para impedir que dois PDFs homônimos sobrescrevam anexos um do outro.
- **Pasta central de anexos:** direciona todas as imagens para uma pasta única do cofre (ex.: `Anexos`). O botão **Padrão** restaura a pasta `_imagens` ao lado de cada `.md`.
- **Tags e âncoras de página:** converte palavras-chave em `tags:` (`#vínculo-terapêutico`) e adiciona âncoras `^p-12` para citação direta entre notas (`[[artigo#^p-12]]`).
- **Anotações em callouts:** destaques e comentários saem formatados como `> [!quote]` e `> [!note]`.

### Integração com o Zotero
1. Clique em **Do Zotero...** na barra da fila.
2. O PDF2MD faz uma **cópia temporária somente leitura** do banco `zotero.sqlite` — funciona com o Zotero aberto ou fechado e nunca altera sua biblioteca.
3. Escolha uma biblioteca (pessoal ou de grupo) ou coleção, marque **Incluir subcoleções** se desejar e clique em **Adicionar PDFs**.
4. Escolha na aba **Obsidian & Zotero** o padrão de nomeação dos arquivos gerados:
   - *Manter nome original do PDF*;
   - *Usar CiteKey* (ex.: `Faraone2015.md`);
   - *Autor (Ano) - Título.md*.

> **Proteção automática:** se o destino estiver em *Mesma pasta do PDF original* e houver arquivos dentro de `Zotero\storage`, o PDF2MD solicita automaticamente outra pasta de destino para não misturar arquivos `.md` dentro da pasta interna do Zotero.

---

## 7. Pré-visualização rápida do Markdown

Antes de disparar um lote extenso, selecione qualquer PDF na fila e clique em **Prévia** (ou botão direito → **Pré-visualizar Markdown**). A janela exibe a ficha YAML, as marcações de página, o texto formatado, as fórmulas em LaTeX e as anotações extraídas das primeiras páginas sem gravar nada no disco.

![Janela de pré-visualização rápida mostrando ficha YAML, fórmula LaTeX e callout do Obsidian](imagens/07_previa_markdown.png)

---

## 8. Pasta vigiada, bandeja e menu do Windows

A aba **Pasta vigiada** permite automatizar a conversão de PDFs recém-baixados ou digitalizados.

![Aba Pasta vigiada com automação, inicialização com o Windows e retenção de relatórios CSV](imagens/05_aba_pasta_vigiada.png)

### Pasta vigiada e bandeja do sistema
- Marque **Converter sozinho os PDFs que chegarem em:** e escolha uma pasta (como `Downloads` ou a pasta do scanner).
- O programa aguarda o término completo da gravação (inclusive downloads `.crdownload` renomeados para `.pdf`) antes de iniciar a conversão.
- PDFs que chegarem enquanto o PDF2MD estiver fechado são convertidos automaticamente na próxima abertura.
- Com a vigilância ativa, minimizar ou fechar a janela envia o programa para a **bandeja do Windows** (perto do relógio). Clique duas vezes no ícone para reabrir, ou use o botão direito para **Pausar/Retomar vigilância** ou **Sair**.
- Marque **Iniciar com o Windows, na bandeja** para que o serviço inicie discretamente a cada login.

### Retenção automática de relatórios CSV
- Todo lote gera um relatório CSV em `Documentos\PDF2MD\Relatórios` (e a pasta vigiada gera um arquivo diário `pasta-vigiada-AAAA-MM-DD.csv`), codificado em UTF-8 com BOM e separador `;` para abrir direto no Excel em português.
- Configure em **Apagar relatórios com mais de N dias** (`30` por padrão; `0` para manter sempre) para evitar acúmulo indefinido.

### Menu do botão direito do Windows
- Clique em **Adicionar ao menu Windows** no cabeçalho para registrar:
  - botão direito em PDFs → **Converter para Markdown (PDF2MD)**;
  - botão direito em pastas (ou no fundo de uma pasta) → **Converter PDFs desta pasta para Markdown**.
- No Windows 11, o item aparece em **Mostrar mais opções** (`Shift + botão direito`). O programa usa **janela única**: novos pedidos são enviados à janela já aberta sem duplicar processos.

---

## 9. Enriquecimento via DOI (CrossRef) e IA de Visão (Ollama)

A aba **DOI & IA** reúne os dois recursos opcionais avançados (desativados por padrão para preservar o modo 100% offline).

![Aba DOI & IA no Modo Escuro com CrossRef e integração local com Ollama e qwen3-vl:8b](imagens/06_aba_doi_ia.png)

### Consulta automática ao CrossRef
- Quando marcada, sempre que o PDF não vier do Zotero e contiver um DOI no texto, o PDF2MD consulta a API gratuita do **CrossRef** para preencher com precisão título, autores, revista, volume, número e intervalo de páginas na ficha YAML.

### IA de Visão local (Ollama) ou na nuvem (OpenAI)
- Refina automaticamente **tabelas sem linhas** (convertendo o recorte em tabela Markdown limpa) e **fórmulas matemáticas complexas** (matrizes, sistemas de várias linhas) usando um modelo multimodal compatível com a API OpenAI.
- **Arranque automático do Ollama:** quando o endpoint aponta para `localhost:11434`, o PDF2MD inicia o `ollama serve` silenciosamente em segundo plano ao abrir e detecta os modelos instalados (priorizando modelos de visão como `qwen3-vl:8b` e `llama3.2-vision:latest`).
- **Botão Detectar:** atualiza a lista de modelos disponíveis no Ollama local.
- **Botão Testar conexão:** valida se o servidor está ativo, se o modelo escolhido está instalado e executa um teste rápido de resposta.
- **Limpeza inteligente:** blocos de raciocínio `<think>...</think>` e cercas de código devolvidos por modelos como o `qwen3-vl:8b` são removidos automaticamente antes da gravação no `.md`.

---

## 10. PDFs protegidos por senha

- PDFs que exigem senha de abertura aparecem com o ícone **🔒 Pede senha — clique duas vezes**.
- Ao final do lote, o PDF2MD solicita a senha de cada arquivo protegido (mostrando *1 de 2*, *2 de 2*...) com as opções **Mostrar a senha**, **Tentar esta senha também nos outros PDFs**, **Pular** e **Pular todos**.
- A senha permanece **apenas na memória** durante a sessão e nunca é salva em disco.
- PDFs apenas com senha de proprietário (que abrem normalmente para leitura) são convertidos sem pedir senha.

---

## 11. Atalhos de teclado e linha de comando (`--cli`)

### Atalhos na interface

| Atalho | Ação |
|---|---|
| `Ctrl+O` | Adicionar arquivos PDF |
| `Esc` | Interromper a conversão em andamento |
| `Delete` | Remover os PDFs selecionados da lista (não apaga do disco) |
| `Alt+↑` / `Alt+↓` | Reordenar arquivos na lista (útil para *Converter e juntar*) |
| Duplo clique | Abre o `.md` (linha convertida) ou pede senha (linha com cadeado) |

### Modo linha de comando (`--cli`)

O mesmo executável `PDF2MD.exe` pode ser usado em scripts PowerShell ou tarefas agendadas sem abrir interface gráfica. O código de saída é `0` quando todos os arquivos são convertidos/pulados e `1` se houver algum erro.

| Opção | Descrição |
|---|---|
| `--cli` | Ativa o modo linha de comando (deve ser o primeiro argumento) |
| `-d`, `--detalhada` | Conversão detalhada (padrão no CLI é rápida) |
| `-p`, `--paginas` | Insere marcadores de página `[p. 12]` |
| `-f`, `--ficha` | Inclui ficha bibliográfica YAML no topo |
| `--sem-ocr` | Desativa o OCR em páginas escaneadas |
| `--ocr-idioma <tag>` | Define o idioma do OCR (ex.: `pt-BR`, `en-US`) |
| `--tabelas-imagem` | Salva também imagem das tabelas Markdown |
| `--sem-anotacoes` | Não extrai anotações e destaques |
| `--obsidian` | Ativa formato Obsidian (`![[img]]`, `#tags`, `^p-12`) |
| `--anexos <pasta>` | Pasta central de imagens no formato Obsidian |
| `-o`, `--out <pasta>` | Pasta de destino dos arquivos `.md` |
| `--manter-subpastas` | Preserva a hierarquia de subpastas no destino |
| `--existente substituir\|pular\|copia` | Comportamento quando o `.md` já existe |
| `--senha <senha>` | Senha para PDFs protegidos |
| `--capitulos` | Divide cada PDF em um `.md` por capítulo |
| `--juntar <arquivo.md>` | Une todos os PDFs informados em um único `.md` |
| `--crossref` | Enriquece a ficha via CrossRef quando houver DOI |
| `--relatorio <arquivo.csv>` | Grava o relatório CSV do lote |
| `--registrar` / `--remover-registro` | Adiciona ou remove o menu do botão direito do Windows |

**Exemplo em PowerShell:**

```powershell
& ".\dist\PDF2MD.exe" --cli --detalhada --ficha --paginas --obsidian `
  --out "D:\CofreObsidian\Leituras" `
  --anexos "D:\CofreObsidian\Anexos" `
  --relatorio "D:\CofreObsidian\relatorio.csv" `
  "D:\Pesquisa\Semestre"
```

---

## 12. Solução de problemas e arquivos do programa

| Mensagem / Situação | Causa provável | Solução |
|---|---|---|
| *Sem texto (ative o OCR)* | PDF escaneado com OCR desativado | Ative **Ler páginas digitalizadas (OCR)** na aba *Conversão* |
| *Sem texto — OCR indisponível* | Pacote de idioma OCR não instalado | Instale em *Configurações → Hora e idioma → Idioma e região* |
| *Pede senha / Senha incorreta* | PDF protegido contra abertura | Dê dois cliques na linha e informe a senha |
| *Arquivo PDF inválido ou danificado* | Download incompleto ou arquivo corrompido | Baixe ou copie o arquivo PDF novamente |
| *Menu do botão direito não aparece* | Windows 11 ou `.exe` movido de pasta | Use *Mostrar mais opções* ou clique em **Atualizar menu Windows** |
| *Ollama não responde no teste* | Modelo ainda carregando ou não baixado | Aguarde a 1ª carga (timeout 120 s) ou clique em **Detectar** |

### Onde o PDF2MD guarda seus dados

| Item | Localização |
|---|---|
| Executável | `dist\PDF2MD.exe` |
| Preferências e perfis | `%APPDATA%\PDF2MD\config.json` |
| Relatórios CSV | `Documentos\PDF2MD\Relatórios` |
| Cópia temporária do Zotero | `%TEMP%\PDF2MD` (apagada automaticamente após leitura) |
| Menu do botão direito | `HKCU\Software\Classes` (apenas para o usuário atual) |
| Inicialização com o Windows | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`PDF2MD`) |
