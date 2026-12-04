# Banco de dados do Perg

PostgreSQL 15+, sem extensões. 33 tabelas + 1 view.

## Banco novo

1. No pgAdmin, crie o banco `perg`.
2. Abra a Query Tool **no banco `perg`** e rode `perg_modelo_banco.sql` inteiro.

Os planos e o primeiro administrador do backoffice são criados pela API na primeira execução.

## Banco que já existia

Rode, em ordem, só os arquivos de `migracoes/` com data posterior à criação do seu banco:

| Arquivo | O que acrescenta |
| --- | --- |
| `2026-11-11_backoffice.sql` | Tabela `administradores` e as colunas `analisado_por` / `aprovado_por` |
| `2026-11-13_integracao.sql` | Canal `api` nos pedidos, `chaves_api`, `webhooks` e `webhook_entregas` |
| `2026-11-25_origens.sql` | Tabela `origens` (pontos de coleta) |
| `2026-11-26_valores_veiculo.sql` | Tabela `empresa_valores_veiculo` (valores pagos por veículo) |
| `2026-12-01_alertas.sql` | Tabelas `alertas` e `alerta_eventos` (alertas do backoffice) |
| `2026-12-02_valor_declarado.sql` | Coluna `valor_declarado` nos pedidos |
| `2026-12-02_planos.sql` | Planos Standard, Professional, Enterprise e Demo (os antigos são desativados) |
| `2026-12-04_entregador_sem_confirmacao.sql` | Entregador pode ficar ativo sem confirmar o celular |

Na dúvida, apague o banco `perg` (botão direito → Delete (Force)), crie de novo e rode o script completo.

## Regra do projeto

O EF Core não gera o banco (sem migrations do EF). Toda mudança entra aqui:
atualize `perg_modelo_banco.sql` **e** crie um arquivo em `migracoes/` com a data, para quem já tem o banco.
