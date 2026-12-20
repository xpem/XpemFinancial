# Distribuição do dinheiro guardado

**Pergunta que responde:** quanto deixar na conta corrente e quanto pode ficar aplicado?

## Camadas, por prazo de uso

| Camada | Quanto (referência, ajustável pelo usuário) | Onde |
|---|---|---|
| Contas do mês | o que vence até a próxima entrada, mais uma folga | conta corrente |
| Reserva de emergência | 3 a 6 meses de gastos; 6 a 12 para renda variável | aplicação de baixo risco com resgate imediato |
| Excedente | o que passar disso | objetivos de prazo mais longo |

Saldo de benefícios (VA/VR/combustível) fica fora da conta.

## Limite do que o app diz

- Pode dizer quanto está além do necessário na conta corrente, ou quanto falta para completar a reserva.
- Não indica produtos nem instituições ("aplique no CDB tal"). Recomendação de investimento é regulada pela CVM.
- Validar os textos com um advogado antes de publicar.
- As faixas são regras fixas no app, não uma decisão do modelo de IA.

## Fases

### Fase 1: metas e situação atual
- [x] Cálculo puro das três camadas, com testes (`Services/Planning/MoneyDistribution.cs`)
- [x] Configuração de quantos meses a reserva deve cobrir (botões − e +, de 1 a 24, padrão 6, salvo neste aparelho)
- [x] Mostrar quanto há em cada camada e a diferença para a meta (cartão "Distribuição do dinheiro", na tela **Fôlego financeiro**)

Como ficou: conta corrente = soma das contas do tipo corrente; reserva = soma das contas de poupança/investimentos; benefícios e contas inativas ou fora do saldo geral ficam de fora. A meta da conta corrente é **um mês de gastos** (folga fixa, por enquanto) e a da reserva é `meses × gasto mensal`. O gasto mensal de referência é o gasto base do fôlego (mediana dos meses completos, sem parcelas) mais as parcelas que já vencem no mês seguinte. O cartão diz quanto falta ou sobra em cada camada, quanto da sobra da conta corrente completaria a reserva (`MovableToReserve`) e o excedente que passa das duas metas. Quem guarda tudo numa conta só vê a reserva em zero e o aviso para criar uma conta de poupança/investimentos. Os textos só comparam com metas; não citam produtos nem instituições.

### Fase 2: liquidez
- [ ] Marcar se a conta de poupança/investimentos tem resgate imediato (campo novo: app, sincronização e servidor)
- [ ] Contar na reserva só o que pode ser resgatado

**Antes de começar a fase 2 (levantado e adiado):**
- O campo novo passa por `AccountDTO`, `AccountReq`, `AccountApiRes`, `AccountService` (push e pull), a tela de edição da conta e, no servidor (`UniqueServer`), por `AccountDTO`, `AccountReq`, `AccountRes`, `AccountService` (três pontos de mapeamento) e uma migração do EF.
- O banco local usa `EnsureCreated`, e `BuildDbService.CurrentDbVersion` (hoje 24) **apaga o banco inteiro** quando muda. Subir a versão perde o que ainda não sincronizou. A alternativa é um `ALTER TABLE ... ADD COLUMN` só quando a coluna faltar.
- O servidor precisa ir ao ar antes do app novo; um servidor antigo ignora o campo e, no pull, a escolha do usuário volta ao padrão.
- Padrão sugerido para o campo: resgate imediato ligado, para contas de poupança/investimentos existentes continuarem contando na reserva.
- Decisões pendentes: ALTER TABLE ou subir a versão; editar o servidor junto ou deixar o campo só local.

### Fase 3: avisos
- [ ] Sugerir transferência quando sobrar na conta corrente
- [ ] Avisar quando a reserva ficar abaixo da meta

## Decisões em aberto

- Um mês de gastos na conta corrente é uma folga boa? Deixar o usuário ajustar, como a meta da reserva?
- O gasto de referência é a mediana total ou só o essencial? (depende da marcação de categorias em [Fôlego financeiro](folego-financeiro.md))
