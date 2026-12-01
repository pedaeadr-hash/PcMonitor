# PC Monitor

Monitor de **CPU e GPU** para Windows que mostra o uso em **tempo real no iPhone** e envia **notificações push** quando algum limite é ultrapassado (temperatura, uso de CPU, VRAM).

Um agente em C# roda no PC, lê os sensores e serve um painel web (PWA) preto e vermelho, inspirado no visual da AMD. O iPhone acessa esse painel de forma privada pelo Tailscale, sem abrir porta no roteador.

---

## Sumário

- [Recursos](#recursos)
- [Como funciona](#como-funciona)
- [Dependências](#dependências)
- [Tutorial de início rápido](#tutorial-de-início-rápido)
- [Por que usar o Tailscale](#por-que-usar-o-tailscale)
- [Como usar no dia a dia](#como-usar-no-dia-a-dia)
- [Estrutura do projeto](#estrutura-do-projeto)
- [API](#api)
- [Solução de problemas](#solução-de-problemas)
- [Segurança](#segurança)
- [Roadmap](#roadmap)

---

## Recursos

- Leitura de **uso e temperatura da CPU**
- Leitura de **uso, temperatura, VRAM e consumo (W) da GPU** (AMD, NVIDIA e Intel)
- Painel em **tempo real** (atualização a cada 1 segundo) via SignalR
- **Alertas push** no iPhone com limites configuráveis:
  - uso de CPU (%)
  - temperatura da CPU (°C)
  - temperatura da GPU (°C)
  - uso de VRAM (%)
  - tempo mínimo acima do limite (segundos) para evitar falsos alarmes
- Anti-spam: o mesmo alerta só se repete depois de 5 minutos
- Limites editáveis direto no celular
- Visual preto e vermelho, com o card piscando quando passa do limite
- Executável único, sem precisar instalar o .NET na máquina final (modo self-contained)

---

## Como funciona

```
┌────────────────────────── PC (Windows) ──────────────────────────┐
│                                                                  │
│  Sensores (LibreHardwareMonitor)                                 │
│          │                                                       │
│          ▼                                                       │
│  PcMonitor.exe  (ASP.NET Core)                                   │
│   ├─ Worker: lê sensores a cada 1 s                              │
│   ├─ SignalR Hub (/hub): envia métricas ao vivo                  │
│   ├─ Verifica limites ──► Web Push (VAPID) ──┐                   │
│   ├─ API REST (/api/*)                       │                   │
│   └─ Serve o PWA (wwwroot)                   │                   │
│                │                             │                   │
│   tailscale serve (HTTPS) :443 → :5080       │                   │
└────────────────┼─────────────────────────────┼───────────────────┘
                 │  rede privada Tailscale     │  serviço de push da Apple
                 ▼                             ▼
          ┌──────────────── iPhone ────────────────┐
          │  PWA instalado na Tela de Início       │
          │  • painel em tempo real                │
          │  • notificações push                   │
          └────────────────────────────────────────┘
```

1. O **agente** lê os sensores a cada segundo e transmite os valores pelo SignalR.
2. Se um valor ficar acima do limite pelo tempo configurado, o agente envia um **Web Push** para os celulares inscritos.
3. O **PWA** no iPhone mostra os dados ao vivo e recebe as notificações.
4. O **Tailscale** cria o caminho privado e com HTTPS entre o celular e o PC.

---

## Dependências

### No PC (Windows 10/11)

| Item | Para quê | Observação |
|---|---|---|
| [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) | Compilar o projeto | Só necessário para compilar. O executável publicado como self-contained não precisa do .NET instalado |
| [Tailscale](https://tailscale.com/download) | Acesso privado e HTTPS | Conta gratuita |
| Permissão de **Administrador** | Ler os sensores de hardware | O app já solicita via manifest |

### Pacotes NuGet (restaurados automaticamente)

| Pacote | Uso |
|---|---|
| `LibreHardwareMonitorLib` | Leitura dos sensores de CPU e GPU |
| `WebPush` | Envio de notificações push com VAPID |
| ASP.NET Core (SignalR incluso) | Servidor web, API e tempo real |

### No iPhone

| Item | Para quê |
|---|---|
| iOS **16.4 ou superior** | Suporte a push em PWA |
| Safari | Instalar o PWA na Tela de Início |
| App **Tailscale** (App Store) | Alcançar o PC |

O cliente SignalR do navegador é carregado do CDN `cdnjs.cloudflare.com`, então o iPhone precisa de internet além da VPN do Tailscale.

---

## Tutorial de início rápido

### 1. Clonar e compilar

```bash
git clone https://github.com/SEU-USUARIO/PcMonitor.git
cd PcMonitor
dotnet run
```

O Windows vai pedir permissão de administrador. Com o app rodando, abra `http://localhost:5080` no navegador do PC e confira se CPU e GPU mostram valores reais.

Para gerar o executável final:

```bash
dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

O resultado fica em `bin\Release\net8.0\win-x64\publish\PcMonitor.exe`.

> Dica: rode os comandos dentro da pasta que contém o arquivo `PcMonitor.csproj`.

### 2. Instalar o Tailscale no PC

1. Baixe e instale em [tailscale.com/download](https://tailscale.com/download) e faça login.
2. No painel de administração, abra a página **DNS** (`login.tailscale.com/admin/dns`).
3. Ative o **MagicDNS** e, em **HTTPS Certificates**, clique em **Enable HTTPS**.

### 3. Publicar o agente na sua rede Tailscale

Com o `PcMonitor.exe` rodando, abra o PowerShell:

```powershell
tailscale serve --bg 5080
```

Na primeira vez, ele pode mostrar um link para habilitar o recurso **Serve** na sua conta. Abra o link, habilite e rode o comando de novo. O resultado será algo como:

```
https://nome-do-seu-pc.tailXXXX.ts.net/
|-- proxy http://127.0.0.1:5080
```

Esse é o endereço que você vai abrir no iPhone. Para desativar: `tailscale serve --https=443 off`.

### 4. Configurar o iPhone

1. Instale o **Tailscale** pela App Store, entre com a **mesma conta** do PC e ligue a VPN.
2. No **Safari**, abra o endereço do passo anterior.
3. Toque em **Compartilhar → Adicionar à Tela de Início**.
4. Feche o Safari e abra o app **pelo ícone novo**. O iOS só libera push para PWA aberto dessa forma.
5. Toque em **Ativar notificações** e aceite o pedido.
6. Toque em **Enviar teste** para confirmar.

Pronto: você já vê o PC em tempo real e recebe alertas.

---

## Por que usar o Tailscale

O painel precisa ser acessível pelo celular, e as notificações push exigem **HTTPS**. Existem alternativas, mas o Tailscale resolve os dois problemas de forma simples:

| Necessidade | Como o Tailscale resolve |
|---|---|
| **Acessar o PC de fora de casa** | Cria uma rede privada (VPN mesh) entre seus aparelhos, funcionando em Wi-Fi, 4G/5G ou qualquer rede |
| **Não expor o PC na internet** | Não precisa abrir porta no roteador nem ter IP fixo. Só aparelhos logados na sua conta enxergam o painel |
| **HTTPS válido** | O `tailscale serve` entrega um endereço HTTPS com certificado real, requisito do Web Push no iOS |
| **Funcionar atrás de CGNAT/operadora** | Atravessa NAT automaticamente, sem configuração de rede |
| **Custo** | Plano gratuito atende o uso pessoal |
| **Facilidade** | Instalar, logar e rodar um único comando |

Alternativas possíveis: Cloudflare Tunnel (exige domínio e mais configuração) ou abrir porta no roteador com DDNS e certificado próprio (mais trabalhoso e menos seguro, não recomendado).

> Sem o Tailscale (ou outra forma de HTTPS), o painel até abre na rede local, mas **as notificações no iPhone não funcionam**.

---

## Como usar no dia a dia

- Deixe o `PcMonitor.exe` aberto no PC (como administrador) e o `tailscale serve` ativo.
- Abra o app **PC Monitor** no iPhone para ver os cards: uso e temperatura da CPU, uso e temperatura da GPU, VRAM e consumo.
- Em **Limites de alerta**, ajuste os valores e toque em **Salvar limites**. Valores padrão:

| Métrica | Padrão |
|---|---|
| CPU uso | 95% |
| CPU temperatura | 90 °C |
| GPU temperatura | 85 °C |
| VRAM | 90% |
| Tempo acima do limite | 10 s |

- Quando um limite é ultrapassado pelo tempo configurado, o card pisca em vermelho e uma notificação chega no celular.

---

## Estrutura do projeto

```
PcMonitor/
├── PcMonitor.csproj        # projeto .NET 8 e pacotes NuGet
├── app.manifest            # solicita execução como administrador
├── Program.cs              # agente: sensores, SignalR, API, push, persistência
├── data.json               # gerado em runtime (chaves VAPID, limites, inscrições)
└── wwwroot/                # PWA
    ├── index.html          # painel em tempo real e configurações
    ├── sw.js               # service worker (recebe push)
    ├── manifest.webmanifest
    ├── icon-192.png
    └── icon-512.png
```

---

## API

| Método | Rota | Descrição |
|---|---|---|
| `GET` | `/api/vapid` | Chave pública VAPID usada na inscrição de push |
| `POST` | `/api/subscribe` | Registra a inscrição push do dispositivo |
| `GET` | `/api/limits` | Retorna os limites atuais |
| `PUT` | `/api/limits` | Atualiza os limites |
| `POST` | `/api/test` | Envia uma notificação de teste |
| `WS` | `/hub` | Hub SignalR; evento `m` com as métricas em tempo real |

---

## Solução de problemas

| Problema | Solução |
|---|---|
| `MSB1003: Especifique um arquivo de solução ou de projeto` | Entre na pasta que contém o `PcMonitor.csproj` antes de rodar o `dotnet` |
| `Serve is not enabled on your tailnet` | Abra o link mostrado pelo comando, habilite o Serve e rode de novo |
| `tailscale` não é reconhecido | Feche e reabra o terminal, ou confirme que o Tailscale foi instalado |
| Valores de CPU/GPU aparecem `0` | Execute como administrador. Alguns modelos de GPU usam nomes de sensor diferentes, abra uma issue com o modelo |
| Página não abre no iPhone | Confira se a VPN do Tailscale está ligada nos dois aparelhos e se o `PcMonitor.exe` está rodando |
| Botão de notificação pede para adicionar à Tela de Início | Abra o app pelo ícone da Tela de Início, não pelo Safari |
| Notificações não chegam | Verifique Ajustes → Notificações → PC Monitor e se o Modo Foco não está bloqueando |
| Firewall do Windows pergunta sobre acesso | Permita em rede privada |

---

## Segurança

- O arquivo `data.json` contém a **chave privada VAPID**. **Não envie para o Git.**
- A API não tem autenticação própria: a proteção vem do Tailscale, que só permite acesso a aparelhos da sua conta. Não exponha a porta 5080 na internet.
- Se o `tailscale serve` for usado, o agente pode escutar apenas em localhost. Troque `http://0.0.0.0:5080` por `http://127.0.0.1:5080` no `Program.cs`.
- Os nomes das máquinas ficam registrados em um ledger público de certificados quando o HTTPS do Tailscale é ativado. Evite nomes com informação pessoal.

Adicione ao `.gitignore`:

```
bin/
obj/
data.json
*.user
.vs/
```

---

## Roadmap

- [ ] Ícone na bandeja do sistema
- [ ] Inicialização automática com o Windows (ou serviço do Windows)
- [ ] Histórico e gráficos de temperatura
- [ ] Monitoramento de RAM, disco e rede
- [ ] Autenticação opcional na API
- [ ] Suporte a Android (o PWA já funciona, falta testar)

---

## Créditos

- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) para leitura de sensores
- [web-push-csharp](https://github.com/web-push-libs/web-push-csharp) para Web Push
- [Tailscale](https://tailscale.com) para a rede privada

## Licença

Defina a licença do seu projeto (por exemplo, MIT) e adicione um arquivo `LICENSE`.
