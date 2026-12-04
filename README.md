# Cliente TFVC

Aplicativo desktop para consultar projetos e branches TFVC de uma coleção do Azure DevOps Server 2022 ou posterior. Usa .NET 11, Avalonia 12 e a API REST, sem dependência de `tf.exe`.

## Executar

Instale o SDK do .NET 11 e execute na raiz:

```sh
dotnet restore src/ClienteTFVC/ClienteTFVC.csproj
dotnet run --project src/ClienteTFVC/ClienteTFVC.csproj
```

Informe a URL HTTPS da coleção, por exemplo `https://servidor/tfs/DefaultCollection`, e escolha autenticação por PAT ou por `DOMÍNIO\usuário` e senha, com acesso aos projetos e permissão de leitura de código. A autenticação por domínio utiliza Negotiate/NTLM conforme oferecido pelo servidor; NTLM gerenciado está habilitado para compatibilidade no macOS e Linux. Kerberos depende da configuração do sistema e do domínio. Selecione um projeto para consultar suas branches TFVC registradas e explorar seus arquivos e pastas. Dê duplo clique em uma pasta para abri-la. Após uma conexão bem-sucedida, os dados de conexão e o identificador do último projeto selecionado são salvos no cofre do sistema. Na próxima abertura, o aplicativo tenta conectar e restaurar esse projeto; se ele estiver indisponível, permite escolher outro. Os cofres utilizados são: Chaves do macOS, Gerenciador de Credenciais do Windows ou Secret Service no Linux. No Linux, instale `secret-tool` (pacote `libsecret-tools` em Debian/Ubuntu) e mantenha um cofre disponível e desbloqueado. Se o cofre não estiver disponível, a conexão funciona, mas os dados não são salvos. A API pode retornar apenas os projetos e branches que o usuário tem permissão para visualizar.

Na lista de branches, um **✓ verde** indica que ao menos um arquivo rastreado daquela branch está presente em um mapeamento local. O indicador não garante que todos os arquivos estejam baixados ou atualizados.

Nas listas de projetos, branches e itens, clique na lista e digite o início do nome para selecionar e revelar a correspondência. Digite a mesma letra novamente para avançar entre nomes que começam com ela; após uma breve pausa, a próxima digitação inicia uma nova busca.

A janela principal oferece temas claro e escuro pelo botão de sol ou lua no cabeçalho; a escolha é salva na pasta de dados do usuário e restaurada na próxima abertura. Ela possui áreas separadas para conexão, projetos, branches e explorador. A conexão é recolhida após uma conexão bem-sucedida e pode ser expandida para alterar os dados; a seção **Mapeamentos locais**, ao lado, pode ser expandida para consultar os destinos configurados.

## Gerar uma publicação

Com o SDK .NET 11 instalado, execute na raiz:

```sh
dotnet publish src/ClienteTFVC/ClienteTFVC.csproj -c Release -p:UseAppHost=false -o ./publicacao
```

Copie o conteúdo de `publicacao` para o computador de destino e execute `dotnet ClienteTFVC.dll` nessa pasta. O destino precisa do runtime .NET 11 e de um ambiente gráfico compatível com Avalonia. No Linux, o armazenamento de credenciais também requer `secret-tool` e um Secret Service disponível. Esta publicação depende do runtime instalado e ainda não é um instalador; sua execução em Windows e Linux precisa ser validada.

## Mapeamentos locais

Os mapeamentos aparecem na seção **Mapeamentos locais** da janela principal. Ao navegar em uma pasta consultada com sucesso no servidor, a seção **Somente no computador** destaca subpastas locais sem correspondência; pelo menu de contexto, é possível abri-las ou revisar os arquivos rastreados, modificados e não rastreados. A comparação não exclui arquivos e não prova que uma pasta foi excluída no servidor. Depois de conectar, selecione um projeto e abra a pasta ou branch desejada no explorador. Clique em **Mapear pasta…**, escolha uma pasta local existente e adicione o mapeamento. Na mesma janela, selecione um mapeamento para alterar sua pasta local ou removê-lo; **Novo** volta ao caminho selecionado no explorador. A lista é armazenada na pasta de dados do usuário, sem senhas ou PATs. Caminhos remotos da mesma coleção e pastas locais sobrepostos são recusados. A comparação é textual e não resolve aliases de links simbólicos; evite mapear destinos que apontem para a mesma pasta por caminhos diferentes.

Selecione um mapeamento e use **Verificar alterações** para consultar uma versão do servidor e visualizar as quantidades de downloads, remoções e conflitos previstos. A verificação não altera arquivos; requer conexão com o projeto e a coleção correspondentes. A preparação de sincronização recusa caminhos com links simbólicos.

Mapear apenas registra a associação. O menu de contexto de uma branch ou pasta permite baixar apenas o caminho selecionado para a pasta correspondente ao mapeamento. A ação **Baixar arquivos novos** baixa arquivos da versão consultada que ainda não existem no destino nem foram rastreados anteriormente, sem substituir ou excluir arquivos locais. A ação **Obter atualizações** também atualiza arquivos rastreados que não foram modificados localmente. Alterações locais e arquivos removidos no servidor ficam pendentes e são preservados. Na janela de pendências, arquivos removidos no servidor podem ser selecionados e excluídos em lote após confirmação. **Selecionar exclusões** seleciona todos esses itens; o aplicativo consulta o servidor uma vez para o lote e verifica o conteúdo local de cada arquivo antes de removê-lo. Arquivos modificados ou que voltaram a existir no servidor são preservados. Em **Alterações pendentes**, use **Identificar renomeações** para consultar o histórico sob demanda. Relações diretas e inequívocas informadas pelo servidor são exibidas junto ao caminho antigo; a consulta não move nem exclui arquivos. Renomeações encadeadas, de pastas ou sem origem informada ainda podem exigir revisão manual. A consulta é limitada a 200 changesets e interrompida se o servidor exigir paginação por token ainda não suportada. Remover um mapeamento não altera os arquivos locais.

Na janela de pendências, **Mesclar alterações** permite revisar as versões base, local e do servidor e editar o resultado antes de aplicá-lo. A versão base é verificada pelo hash registrado; mudanças em trechos separados são combinadas e conflitos recebem marcadores para resolução manual. O arquivo e a versão do servidor são verificados novamente antes da gravação, e o resultado permanece uma alteração local. A mesclagem aceita somente texto UTF-8 de até 1 MB; alterações grandes demais, arquivos binários ou uma base indisponível exigem resolução manual. Ela não envia arquivos ao servidor.

Na janela de pendências, conflitos com um arquivo local existente podem ser resolvidos individualmente com **Usar versão do servidor**, após confirmação. O aplicativo consulta a versão atual e interrompe a substituição se o arquivo local mudar após a confirmação. Para um arquivo rastreado ausente, a mesma ação permite restaurá-lo. Se um arquivo local modificado foi removido no servidor, **Excluir conflito local** permite excluí-lo individualmente após confirmação e nova verificação. O aplicativo ainda não implementa autenticação automática com as credenciais da sessão. A compatibilidade com um servidor específico e a execução em cada sistema operacional precisam ser validadas no ambiente de destino.

## Testes

Execute `dotnet test src/ClienteTFVC.slnx`. Para executar uma classe de testes, use `dotnet test src/ClienteTFVC.slnx --filter FullyQualifiedName~SyncIntegrationTests`. Em ambientes que bloqueiam sockets locais, execute as verificações diretamente com `dotnet run --project tests/ClienteTFVC.Tests/ClienteTFVC.Tests.csproj`. A [configuração de GitHub Actions](.github/workflows/validacao.yml) prepara compilação e testes no Windows, macOS e Linux quando o projeto estiver em um repositório com Actions habilitado; isso não substitui os testes reais de interface, cofre e servidor descritos na [matriz de validação](docs/VALIDACAO.md).

## Planejamento

Consulte [o plano de desenvolvimento](docs/PLANEJAMENTO.md) para etapas, critérios de aceite e diretrizes de interface.

Ao fechar a janela durante um download, a operação é cancelada e o aplicativo aguarda a finalização ou limpeza do arquivo em andamento. Em encerramentos forçados pode restar um arquivo temporário; uma atualização interrompida de arquivo rastreado é verificada na próxima operação do mesmo mapeamento. Um encerramento forçado no instante entre gravar um arquivo novo e registrar seu estado pode fazer esse arquivo aparecer como conflito, sem ser sobrescrito automaticamente.
