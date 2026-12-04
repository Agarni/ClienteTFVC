# Validação da sincronização

## Evidências disponíveis

| Ambiente | Resultado | Limitações |
| --- | --- | --- |
| macOS arm64, .NET SDK 11.0.100 | Compilação e publicação Release e 49 verificações automatizadas locais | Publicação gerada, mas não executada; não é validação visual ou de cofre. Os novos fluxos precisam ser exercitados no servidor real. |
| Windows | Não executado | Autenticação, cofre, caminhos, interface e sincronização precisam de teste real. |
| Linux | Não executado | Autenticação, Secret Service, caminhos, interface e sincronização precisam de teste real. |

A conexão, o download inicial e a atualização foram validados anteriormente no servidor do usuário; a versão e atualização do servidor e a cobertura dos cenários não foram registradas.

A configuração de GitHub Actions em `.github/workflows/validacao.yml` prepara uma matriz de compilação e testes para os três sistemas. Ela ainda não foi executada; seus resultados não comprovam autenticação, cofre, interface ou acesso a um servidor real.

## Cenários a registrar em cada sistema

Informar versão do sistema, arquitetura, versão do servidor e método de autenticação. Usar uma coleção e arquivos de teste para conferir:

- PAT e, quando disponível, domínio/senha; salvar e recuperar credenciais no cofre, inclusive cofre indisponível.
- Download inicial, binários, pastas e atualização incremental; repetição sem mudanças.
- Exclusões em lote, arquivo local modificado, arquivo ausente e arquivo que reaparece no servidor.
- Cancelamento e recuperação após interrupção, com conferência dos arquivos locais e do estado.
- Renomeação remota: verificar que os caminhos são apresentados como adição e exclusão sem apagar alterações locais. Consultar **Identificar renomeações** e verificar as relações diretas retornadas pelo servidor. Renomeações encadeadas e de pastas ainda não são identificadas.
- Interface, seleção múltipla, confirmação, teclado e caminhos com caracteres especiais.

Não registrar credenciais, conteúdo sensível ou caminhos privados nas evidências.
