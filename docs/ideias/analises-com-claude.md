# Análises de gastos com o Claude

**Objetivo:** explicar em linguagem simples o que os números mostram e sugerir onde ajustar.

## Fluxo

1. O app pede a análise ao servidor (`POST /financial/analysis`), autenticado.
2. O C# calcula os números: totais por categoria e mês, medianas, desvios. O modelo não faz contas.
3. O servidor envia ao Claude só esses totais e recebe JSON em formato fixo.
4. O app mostra o resultado na tela **Médias e Projeções**.

## Análises

- **Resumo dos gastos:** para onde foi o dinheiro e quais categorias subiram.
- **Fora do padrão:** explicar os meses destacados no gráfico.
- **Cenários sugeridos:** por exemplo "reduzir R$ 300 em delivery", preenchendo a simulação com um toque.
- **Assinaturas e recorrentes:** exige enviar descrições das transações.

## O que o servidor (UniqueServer) já tem

- `FinancialController` autenticado, com transações e categorias por usuário.
- Projeto `ClaudeService` com o SDK oficial `Anthropic` e a chave lida da configuração.
- Modelo de limite diário e registro de tokens em `ItemIdentificationService`.

## Fases

### Fase 1: resumo dos gastos, no servidor
- [ ] Consulta de transações por período (a listagem atual filtra por data de atualização)
- [ ] Agregação em C#, com testes
- [ ] Método de texto no `ClaudeService` (hoje só trata imagem)
- [ ] Configuração própria de modelo, sem alterar o das fotos
- [ ] Rota `POST /financial/analysis` com resposta em formato fixo
- [ ] Tratar recusa e resposta cortada

### Fase 2: controle de custo
- [ ] Tabela de análises, com registro de tokens
- [ ] Limite diário por usuário
- [ ] Reaproveitar a última análise se os dados não mudaram

### Fase 3: no app
- [ ] Consentimento antes do primeiro envio e texto na política de privacidade (LGPD)
- [ ] Exibir o resumo em **Médias e Projeções**, com estado offline e de erro

### Fase 4: cenários sugeridos
- [ ] Resposta com cenários (entrada ou saída, aumento ou redução, valor)
- [ ] Botão que aplica o cenário na simulação do gráfico

## Modelo e custo

Estimativa supondo cerca de 3 mil tokens de entrada e 1,5 mil de saída por análise (não medido):

| Modelo | Custo aproximado |
|---|---|
| `claude-opus-5-5` | US$ 0,04 |
| `claude-haiku-5-5` | US$ 0,001 |

Começar pelo Opus 5.5 e comparar com o Haiku 5.5 nos mesmos dados antes de decidir pelo custo.

## Limites

- Enviar totais, não descrições, até haver consentimento específico.
- Sem recomendação de investimentos.
- O servidor só enxerga o que o app já sincronizou.

## Decisões em aberto

- Análise sob demanda (botão) ou automática no fim do mês?
- Qual o limite diário por usuário?
