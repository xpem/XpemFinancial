# Fôlego financeiro

**Pergunta que responde:** se a renda principal parar, por quantos meses o dinheiro guardado dura?

## Cálculo

```
meses de fôlego = reserva ÷ (gasto mensal − outras entradas)
```

| Reserva | Gasto mensal | Outras entradas | Fôlego |
|---|---|---|---|
| R$ 18.000 | R$ 4.000 | R$ 1.000 | 6 meses |
| R$ 18.000 | R$ 3.000 | R$ 1.000 | 9 meses |

Se as outras entradas cobrirem os gastos, não há divisão a fazer: mostrar que a reserva não é consumida.

## O que o app já tem

- Saldo por conta (`AccountDTO.CurrentBalance`) e tipo: corrente, poupança/investimentos, benefícios.
- Regras recorrentes mensais (`RecurringRuleDTO`), úteis para sugerir qual é a renda principal.
- Mediana mensal de entradas e saídas (`AveragesProjectionsVM`).

## Cuidados para o número não enganar

- **Benefícios (VA/VR/combustível):** normalmente acabam junto com o emprego. O saldo não conta como reserva, e os gastos pagos com eles passam a sair do dinheiro da pessoa.
- **Parcelas futuras:** continuam vencendo durante o período.
- **Mês atual incompleto:** a mediana da tela de projeções inclui o mês em andamento. Para o fôlego, usar só meses fechados.
- **Pouco histórico:** avisar quando houver poucos meses com dados.

## Fases

### Fase 1: cálculo simples
- [x] Cálculo puro (sem tela), com testes (`Services/Planning/RunwayCalculator.cs`)
- [x] Reserva = poupança/investimentos ativas e incluídas no saldo geral, ou todo o saldo (exceto benefícios) para quem usa uma conta só
- [x] Usuário informa a renda principal que seria perdida
- [x] Mostrar o número de meses em tela própria (**Fôlego financeiro**, no menu), com gráfico do saldo da reserva nos próximos 12 meses

Como ficou: a tela tem a opção "Usar todo o saldo". Ela já começa ligada quando o usuário não tem conta de poupança/investimentos; depois que ele mexe, vale a escolha dele. O saldo vem de `GetBalanceAsync` (o mesmo da tela de contas), não do `CurrentBalance` gravado na conta. Gasto e entradas são a mediana dos últimos 6 meses completos (o mês atual fica de fora). O gráfico mostra o saldo caindo mês a mês até zero, com a marca "sem reserva" no mês em que acaba; se a reserva nunca acaba, a linha não chega a zero. Com menos de 3 meses completos o resultado aparece com aviso; sem nenhum, não aparece. O número é arredondado para baixo em uma casa.

### Fase 2: cenário mais realista
- [x] Sugerir a renda principal, com confirmação do usuário (botão "Usar este valor")
- [x] Campo para valores extras (rescisão, FGTS, seguro-desemprego), somados à reserva de uma vez
- [x] Somar parcelas futuras
- [x] Salvar a renda e os valores extras informados, e a escolha de "usar todo o saldo", entre visitas (`Preferences`, só neste aparelho)
- [x] Gráfico de saldo caindo até zero, com o mês em que o dinheiro acaba (feito já na fase 1)

Sugestão da renda principal: entre as entradas dos meses completos, agrupadas pela descrição, vale a de maior valor mensal (mediana) que aparece em pelo menos metade dos meses. Um bônus avulso não ganha de um salário que cai todo mês. Não usa as regras recorrentes, porque muita gente lança o salário como transação comum (`Services/Planning/MainIncomeSuggester.cs`).

Parcelas: o app grava todas as parcelas de uma compra de uma vez, com data futura (`Repetition.Monthly`). O gasto base é a mediana dos meses completos **sem** as parcelas, e as que ainda vão vencer entram mês a mês, a partir do mês seguinte (o mês atual já está no saldo). Assim nada é contado duas vezes, e a curva do gráfico fica mais íngreme enquanto há parcelas. Lançamentos de regras recorrentes não entram à parte, porque já estão no gasto base. Entrada que sobra num mês não vira reserva. Seguro-desemprego é pago em parcelas, mas aqui entra de uma vez, um pouco otimista.

### Fase 3: "apertando o cinto"
### - [ ] Marcar categorias como essenciais (campo novo: app, sincronização e servidor)
### - [ ] Comparar o fôlego com o gasto atual e só com o essencial

## Decisões em aberto

- Com todo o saldo, o dinheiro das contas do mês entra na reserva. Vale descontar uma folga?
- Seguro-desemprego entrar mês a mês, e não de uma vez?
- Quantos meses fechados são o mínimo para mostrar o resultado?
