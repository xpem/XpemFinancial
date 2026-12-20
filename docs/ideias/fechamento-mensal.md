# Fechamento mensal e lembrete

**Pergunta que responde:** como manter o app atualizado para quem não lança gastos todo dia, e só confere as contas, os investimentos e a fatura do cartão uma vez por mês?

A notificação é só a porta de entrada. O valor está numa tela de fechamento que leva 2 minutos, e o lembrete leva o usuário até ela.

## Fluxo do fechamento

Uma tela única, aberta pelo menu ou pelo lembrete:

1. Cada conta e investimento aparece com o campo **saldo atual**.
2. Cada cartão aparece com o campo **valor da fatura**.
3. Ao confirmar, o app gera um lançamento de **ajuste** pela diferença entre o saldo informado e o saldo calculado. Fatura informada vira uma saída no cartão.
4. O mês passa a constar como **fechado**.

Se a diferença for zero, nada é lançado.

## Quando o lembrete dispara

O sinal é "o mês não está fechado", não "faltam lançamentos". Quem usa o app só uma vez por mês nunca terá lançamentos diários.

- Um lembrete nos últimos dias do mês e um de reforço por volta do dia 3 do mês seguinte. Depois disso, silêncio até o próximo ciclo.
- Não dispara se o mês já foi fechado, nem para quem lançou durante o mês e está com as contas em dia.
- O usuário escolhe o dia e pode desligar.

## Texto e privacidade

- Tom de rotina: "Hora de fechar o mês: leva 2 minutos". Sem cobrança.
- Sem valores nem saldos no texto. Só o link para a tela de fechamento.

## Cuidados

- **Ajustes escondem o detalhe.** O ajuste não tem categoria de verdade. Deve aparecer separado ("ajuste de saldo") nas médias, nas projeções e no fôlego, para não distorcer a mediana de gastos.
- **Ajuste de saldo não é gasto.** Dinheiro que sumiu da conta pode ser saída, ou pode ser erro de um lançamento antigo. Só a fatura do cartão vira despesa de fato.
- **Mês incompleto.** Os cálculos que usam meses completos (fôlego, médias) precisam saber que um mês fechado só por ajuste tem pouco detalhe por categoria.

## Fases

### Fase 1: tela de fechamento
- [ ] Listar contas, investimentos e cartões com os campos de saldo e fatura
- [ ] Gerar o lançamento de ajuste pela diferença, com tipo próprio para poder filtrar
- [ ] Registrar o mês como fechado
- [ ] Testes do cálculo da diferença

### Fase 2: lembrete
- [ ] Detectar mês não fechado
- [ ] Disparar o lembrete nas datas acima, com no máximo duas notificações por mês
- [ ] Abrir direto na tela de fechamento
- [ ] Configuração: dia do lembrete e opção de desligar

### Fase 3: tratar o ajuste nas análises
- [ ] Excluir ajustes de saldo das médias, das projeções e do fôlego
- [ ] Mostrar "mês fechado só por ajuste" onde o detalhe por categoria faltar

## Decisões em aberto

- Canal do lembrete: notificação local do aparelho (funciona offline, só neste aparelho) ou e-mail pelo servidor (vale para qualquer aparelho, exige envio de e-mail)?
- O ajuste entra como lançamento comum com tipo próprio, ou como um registro separado?
- O que fazer se o usuário informar um saldo muito diferente do calculado? Avisar antes de gravar?
- O fechamento é por mês-calendário ou pelo ciclo da fatura de cada cartão?
