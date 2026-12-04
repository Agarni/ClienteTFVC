# Planejamento do Cliente TFVC

## Objetivo e limites

Construir um aplicativo desktop para Azure DevOps Server 2022 ou superior, com TFVC, no Windows, macOS e Linux. A primeira entrega funcional deve permitir navegar projetos e pastas, escolher um destino local e obter uma cópia completa ou somente as atualizações. Não depender de `tf.exe`, Visual Studio, Git ou serviços externos para executar essas funções.

A API REST permite obter itens e conteúdo, mas a sincronização local será desenvolvida pelo aplicativo. Não prometer equivalência com workspaces TFVC, check-out, check-in, locks ou alterações pendentes do Visual Studio. Essas funções estão fora do escopo inicial.

## Estado atual

- Solução em `src/ClienteTFVC.slnx`; projeto em `src/ClienteTFVC/` com .NET 11 e Avalonia 12.2.
- Conexão por PAT ou `DOMÍNIO\usuário` e senha; listagem de projetos e branches TFVC registradas.
- As listas de projetos, branches e itens permitem localizar nomes por digitação.
- A última conexão bem-sucedida é salva no cofre do sistema. Projetos, branches e pastas podem ser consultados, com mapeamentos locais persistidos.
- Há download de arquivos novos, verificação de alterações, barra de progresso e obtenção incremental de arquivos rastreados sem mudanças locais. O usuário validou a conexão, o download inicial e a obtenção de atualizações no servidor dele; versão exata do servidor, cobertura dos cenários e demais sistemas operacionais ainda precisam de registro.
- Fechamento normal solicita cancelamento; atualizações de arquivos rastreados possuem registro de recuperação. Existem testes automatizados locais. Exclusões remotas de arquivos não modificados podem ser aplicadas em lote após confirmação, com uma consulta ao servidor por lote e verificação de cada arquivo local; conflitos de conteúdo podem ser resolvidos individualmente escolhendo a versão do servidor, restaurando arquivo local ausente ou confirmando a exclusão de arquivo modificado removido no servidor; há consulta opcional ao histórico para indicar renomeações diretas e inequívocas informadas pelo servidor; renomeações encadeadas ou de pastas e get completo continuam pendentes.
- A documentação inclui publicação dependente do runtime; instaladores por plataforma ainda não foram preparados. A configuração de GitHub Actions para build e testes nos três sistemas está preparada, mas ainda não foi executada; as evidências e os cenários pendentes estão em [VALIDACAO.md](VALIDACAO.md).
- Conflitos de texto UTF-8 rastreado podem ser mesclados localmente com prévia e confirmação; o fluxo ainda precisa ser validado visualmente e no servidor real.
- Não há comprovação completa para Windows, macOS e Linux. A janela principal recebeu novo layout com cartões e alternância entre temas claro e escuro; acessibilidade e validação visual multiplataforma ainda precisam de trabalho; a escolha do tema é salva localmente.

## Decisões e premissas

- Usar HTTPS, a API REST compatível com Server 2022 (7.0 inicialmente) e permissões do usuário conectado. Tratar versões posteriores e diferenças entre servidores com testes, sem assumir compatibilidade irrestrita.
- Uma branch TFVC registrada não equivale a uma pasta comum: oferecer navegação de itens independentemente da lista de branches.
- A sincronização pertence ao aplicativo. Cada mapeamento associa coleção, caminho TFVC e diretório local; armazenar seu estado sem credenciais. O cofre do sistema guarda os dados sensíveis.
- Nunca alterar silenciosamente arquivos locais modificados, não rastreados ou que tenham conflito. Exibir o plano e exigir decisão explícita antes de sobrescrever ou excluir esses arquivos.
- Priorizar operações de leitura do servidor. Não fazer check-in, alterar configuração do servidor ou apagar dados remotos.

## Etapas de implementação

### 1. Fundamentos e validação de conexão

- Separar interface, estado de apresentação, cliente REST, armazenamento de credenciais e sincronização. Adotar MVVM, injeção de dependência simples e operações assíncronas canceláveis.
- Introduzir testes automatizados e abstrações para HTTP, armazenamento e sistema de arquivos. Manter `MainWindow` pequena; mover estilos para recursos Avalonia reutilizáveis.
- Corrigir eventuais falhas de paginação, cancelamento, autenticação, troca rápida de projeto e mensagens HTTP. Preservar HTTPS e não registrar segredos.
- Validar PAT e domínio/senha, leitura e atualização de credenciais nos três sistemas; informar claramente quando o cofre estiver indisponível.

**Aceite:** testes de serviços passam; a conexão permanece responsiva, erros de autenticação e permissão são compreensíveis e não há segredos em logs.

### 2. Interface moderna e navegação

- Criar uma área de trabalho com barra superior de conexão, navegação lateral de projetos, árvore de branches e pastas, painel principal de itens e barra de status/progresso. Oferecer busca/filtro, atualização e seleção clara do caminho.
- Definir identidade visual consistente: hierarquia tipográfica, espaçamento, cores, ícones vetoriais e componentes para botões, campos, listas e diálogos. Implementar temas claro e escuro, respeitar escala de tela e contraste, navegação por teclado e nomes acessíveis.
- Apresentar estados de carregamento, vazio, erro e indisponibilidade; operações longas não bloqueiam a interface. Adaptar o layout a tamanhos de janela usuais sem ocultar ações essenciais.
- Explorar pastas sob `$/Projeto` e consultar conteúdo sob demanda; diferenciar visualmente branches registradas, pastas e arquivos. Respeitar permissões e paginação, quando aplicável.

**Aceite:** usuário seleciona projeto e navega até uma pasta ou branch; árvore grande não congela a tela; uso por teclado e temas são verificados nas três plataformas.

### 3. Mapeamentos e obtenção completa

- Permitir escolher caminho TFVC e pasta local, mostrar resumo e confirmar o primeiro download. Validar destino, permissões, espaço, caminhos inválidos, colisões de maiúsculas/minúsculas e nomes incompatíveis com o sistema de arquivos.
- Fixar uma versão de referência consistente, listar itens nessa versão e baixar arquivos vinculados a ela. Validar na API do servidor como obter e aplicar o changeset de referência antes de implementar; não marcar como consistente uma listagem sujeita a alterações concorrentes.
- Baixar para arquivos temporários no destino, verificar conclusão e substituir atomicamente quando possível. Limitar concorrência; oferecer progresso, cancelamento, erros por arquivo e retomada ou nova tentativa segura.
- Guardar manifesto versionado por mapeamento com identidade do servidor, caminho remoto, versão aplicada e informações suficientes para identificar alterações locais. Atualizar o estado somente após cada operação confirmada; registrar conclusão da sincronização apenas depois do sucesso integral.

**Aceite:** uma cópia inicial corresponde à versão de referência, inclusive arquivos binários e estrutura de diretórios; interrupções ou falhas não são registradas como sucesso e não destroem arquivos existentes.

### 4. Obtenção incremental e conflitos

- Comparar a versão aplicada com uma nova versão de referência usando as APIs TFVC disponíveis. Avaliar alterações, adições, exclusões e renomeações; quando não for possível determinar um delta confiável, comparar inventários completos e baixar apenas o necessário.
- Verificar alterações locais com base no manifesto e conteúdo, não apenas em datas. Apresentar previamente ações e conflitos; permitir cancelar e resolver cada conflito. Nunca excluir itens não rastreados automaticamente.
- Aplicar ações de modo recuperável, atualizar o manifesto após sucesso e manter o changeset anterior se a operação estiver incompleta. Detectar mapeamentos sobrepostos e execução simultânea no mesmo destino.

**Aceite:** alterações remotas são refletidas corretamente, inclusive exclusões e renomeações; um segundo get sem alterações não baixa arquivos desnecessariamente; arquivos locais modificados e não rastreados permanecem preservados até decisão do usuário.

### 5. Qualidade, distribuição e documentação

- Criar testes de unidade para planejamento, comparação, caminhos e conflitos; testes HTTP com servidor simulado para paginação, falhas, cancelamento e autenticação; testes de integração com uma coleção TFVC de teste.
- Executar cenários reais em Windows, macOS e Linux: PAT, domínio quando disponível, cofre, primeira obtenção, atualização, conflitos e cancelamento. Registrar versões, arquitetura, limitações e resultados. Adicionar testes de interface acessível e inspeção visual para temas e escalas.
- Automatizar build e testes na CI para os três sistemas. Preparar pacotes adequados a cada plataforma e documentar instalação, requisitos de certificados, `secret-tool` no Linux e solução de problemas.

**Aceite:** matriz de testes preenchida com evidências, builds reproduzíveis e instruções de instalação e recuperação de erros revisadas.

## Regras para implementadores

1. Trabalhar por etapa, com mudanças pequenas e revisáveis. Atualizar este plano e o README quando o comportamento mudar; não marcar testes não executados como concluídos.
2. Antes de usar uma API TFVC, conferir sua documentação para a versão do servidor e testar paginação, conteúdo binário, caminhos codificados e limites de resposta. Referências: [itens TFVC](https://learn.microsoft.com/en-us/rest/api/azure/devops/tfvc/items/get?view=azure-devops-rest-7.0), [branches TFVC](https://learn.microsoft.com/en-us/rest/api/azure/devops/tfvc/branches/get-branches?view=azure-devops-rest-7.0) e [versões da API](https://learn.microsoft.com/en-us/rest/api/azure/devops/).
3. Não armazenar senhas ou PATs em arquivos de configuração, manifesto, argumentos de processo ou logs. Não desabilitar validação de certificados para contornar erros.
4. Testar os fluxos afetados e documentar o que não foi validado. Antes de modificar ou excluir arquivos locais, demonstrar o comportamento com testes de conflito e recuperação.

## Questões a confirmar antes do get

- Qual é a versão e atualização exata do Azure DevOps Server e quais métodos de autenticação estão habilitados?
- O get deve funcionar em qualquer pasta TFVC, além de branches registradas? Este plano assume que sim.
- Como o usuário deseja resolver conflitos: manter local, substituir pelo servidor ou escolher arquivo a arquivo? O padrão inicial deve preservar o arquivo local.
- Há necessidade de múltiplos mapeamentos, filtros de pastas ou uso simultâneo com workspaces de outras ferramentas? Até serem definidos, evitar mapeamentos sobrepostos e não assumir interoperabilidade com outros clientes.
