1) Instale o .NET 8 SDK.
2) Na pasta: dotnet run   (abre pedindo admin por causa dos sensores)
   ou publicar: dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
3) Teste no PC: http://localhost:5080
4) Instale o Tailscale no PC e no iPhone, depois no PC:  tailscale serve --bg 5080
   Abra no Safari do iPhone a URL https://<seu-pc>.<tailnet>.ts.net
5) Safari -> Compartilhar -> Adicionar à Tela de Início -> abra pelo ícone -> Ativar notificações.
