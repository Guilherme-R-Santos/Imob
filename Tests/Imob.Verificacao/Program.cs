using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Imob.Services;
using Newtonsoft.Json.Linq;

var total = 0;
void Verificar(bool condicao, string nome)
{
    total++;
    if (!condicao) throw new Exception($"Falhou: {nome}");
}

SolicitacaoAcesso Dados() => new() { Nome = "Maria", Email = "maria@example.com", Login = "maria" };
var dados = Dados();
Verificar(dados.Validar() == null, "solicitação válida");
dados.Nome = new string('a', 150); dados.Login = new string('b', 100); dados.Telefone = new string('1', 30); dados.Descricao = new string('c', 2000);
Verificar(dados.Validar() == null, "limites aceitos");
dados.Nome += "a"; Verificar(dados.Validar() != null, "nome acima do limite");
dados = Dados(); dados.Nome = " "; Verificar(dados.Validar() != null, "nome obrigatório");
dados = Dados(); dados.Login = ""; Verificar(dados.Validar() != null, "login obrigatório");
dados = Dados(); dados.Login = new string('a', 101); Verificar(dados.Validar() != null, "login acima do limite");
dados = Dados(); dados.Email = "inválido"; Verificar(dados.Validar() != null, "e-mail inválido");
dados.Email = new string('a', 245) + "@test.com"; Verificar(dados.Validar() == null, "e-mail no limite");
dados.Email = new string('a', 246) + "@test.com"; Verificar(dados.Validar() != null, "e-mail acima do limite");
dados = Dados(); dados.Telefone = new string('1', 31); Verificar(dados.Validar() != null, "telefone acima do limite");
dados = Dados(); dados.Descricao = new string('x', 2001); Verificar(dados.Validar() != null, "descrição acima do limite");
Verificar(AcessoService.ValidarSenha("atual", "Abcdef1!", "Abcdef1!") == null, "senha mínima");
Verificar(AcessoService.ValidarSenha("atual", "Abcdef1234567890123!", "Abcdef1234567890123!") == null, "senha máxima");
foreach (var senha in new[] { "Abcde1!", "Abcdef12345678901234!", "abcdef1!", "ABCDEF1!", "Abcdefg!", "Abcdef12" })
    Verificar(AcessoService.ValidarSenha("atual", senha, senha) != null, "senha inválida");
Verificar(AcessoService.ValidarSenha("", "Abcdef1!", "Abcdef1!") != null, "senha atual obrigatória");
Verificar(AcessoService.ValidarSenha("atual", "Abcdef1!", "diferente") != null, "confirmação");

foreach (var (loginVazio, senhaVazia) in new[] { ("", ""), ("", "senha"), ("usuario", ""), ("  ", "senha"), ("usuario", "  ") })
    Verificar(AutenticacaoService.ValidarCampos(loginVazio, senhaVazia) == "Informe o usuário e a senha.", "campos vazios de login");
Verificar(AutenticacaoService.ValidarCampos("usuario", " senha ") == null, "credenciais preenchidas preservadas");

string? rota = null, corpo = null, autorizacao = null;
int chamadas = 0;
var handler = new Simulador(async request =>
{
    chamadas++;
    rota = request.RequestUri!.AbsolutePath;
    corpo = request.Content == null ? null : await request.Content.ReadAsStringAsync();
    autorizacao = request.Headers.Authorization?.ToString();
    return new HttpResponseMessage(HttpStatusCode.Accepted);
});
using var client = new HttpClient(handler) { BaseAddress = new Uri("https://example.invalid/") };
foreach (var (loginTeste, senhaTeste) in new[]
{
    ("usuario", "Senha123!"),
    ("nome+teste&x=y#z% espaço", "Abc1&+%#?= /á"),
    ("maria@example.com", "Senha1%2B+&"),
    ("João", "Senha1!ç")
})
{
    handler.Responder = async request =>
    {
        chamadas++;
        var uri = request.RequestUri!;
        Verificar(request.Method == HttpMethod.Post && uri.AbsolutePath == "/Usuario/Login" && uri.Query == "" && uri.Fragment == "", "login POST sem credenciais na URL");
        Verificar(request.Content?.Headers.ContentType?.MediaType == "application/json", "login com JSON");
        var json = JObject.Parse(await request.Content!.ReadAsStringAsync());
        Verificar(json.Value<string>("login") == loginTeste && json.Value<string>("senha") == senhaTeste && json.Count == 2, "credenciais preservadas no corpo");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"token\":\"token-ficticio\",\"expiration\":\"2027-01-01T00:00:00Z\",\"tipo\":\"Bearer\"}") };
    };
    var chamadasAntesLogin = chamadas;
    using var respostaLogin = await AutenticacaoService.LoginAsync(client, loginTeste, senhaTeste);
    var respostaJson = JObject.Parse(await respostaLogin.Content.ReadAsStringAsync());
    Verificar(respostaLogin.StatusCode == HttpStatusCode.OK && respostaJson.Value<string>("token") == "token-ficticio" && respostaJson.Value<string>("tipo") == "Bearer" && respostaJson["expiration"] != null, "resposta de login preservada");
    Verificar(chamadas == chamadasAntesLogin + 1, "login sem retentativa");
}
foreach (var (status, trecho) in new[]
{
    (HttpStatusCode.BadRequest, "Não foi possível processar o login. Verifique os dados informados e a configuração HTTPS da API."),
    (HttpStatusCode.Unauthorized, "Usuário ou senha incorretos, ou usuário inativo."),
    (HttpStatusCode.TooManyRequests, "Muitas tentativas de login. Aguarde pelo menos um minuto antes de tentar novamente.")
})
{
    var chamadasAntesLogin = chamadas;
    handler.Responder = request => { chamadas++; return Task.FromResult(new HttpResponseMessage(status)); };
    using var resposta = await AutenticacaoService.LoginAsync(client, "usuario", "senha-ficticia");
    Verificar(resposta.StatusCode == status && AutenticacaoService.MensagemErro(status) == trecho, "mensagem de erro de login");
    Verificar(chamadas == chamadasAntesLogin + 1, "erro sem retentativa");
}
handler.Responder = request => { chamadas++; throw new HttpRequestException("falha simulada"); };
var chamadasAntesFalha = chamadas;
try { using var resposta = await AutenticacaoService.LoginAsync(client, "usuario", "senha-ficticia"); throw new Exception("Falha de conexão não propagada"); }
catch (HttpRequestException) { Verificar(chamadas == chamadasAntesFalha + 1, "conexão sem retentativa"); }
using (var inseguro = new HttpClient(handler) { BaseAddress = new Uri("http://example.invalid/") })
{
    chamadasAntesFalha = chamadas;
    try { using var resposta = await AutenticacaoService.LoginAsync(inseguro, "usuario", "senha-ficticia"); throw new Exception("HTTP remoto aceito"); }
    catch (InvalidOperationException) { Verificar(chamadas == chamadasAntesFalha, "HTTP remoto bloqueado antes do envio"); }
}
handler.Responder = request => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
using (var local = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000/") })
using (var resposta = await AutenticacaoService.LoginAsync(local, "usuario", "senha-ficticia"))
    Verificar(resposta.StatusCode == HttpStatusCode.OK, "HTTP local permitido para desenvolvimento");
var servidor = new TcpListener(IPAddress.Loopback, 0);
servidor.Start();
try
{
    var porta = ((IPEndPoint)servidor.LocalEndpoint).Port;
    using var clienteRedirecionamento = AutenticacaoService.CriarCliente(new Uri($"http://127.0.0.1:{porta}/"));
    var conexao = servidor.AcceptTcpClientAsync();
    var loginRedirecionado = AutenticacaoService.LoginAsync(clienteRedirecionamento, "usuario", "senha-ficticia");
    using var socket = await conexao.WaitAsync(TimeSpan.FromSeconds(5));
    using var stream = socket.GetStream();
    var respostaHttp = Encoding.ASCII.GetBytes("HTTP/1.1 307 Temporary Redirect\r\nLocation: /repetir\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
    await stream.WriteAsync(respostaHttp);
    using var resposta = await loginRedirecionado.WaitAsync(TimeSpan.FromSeconds(5));
    Verificar(resposta.StatusCode == HttpStatusCode.TemporaryRedirect, "redirecionamento não reenviado automaticamente");
}
finally { servidor.Stop(); }
handler.Responder = async request =>
{
    chamadas++;
    rota = request.RequestUri!.AbsolutePath;
    corpo = request.Content == null ? null : await request.Content.ReadAsStringAsync();
    autorizacao = request.Headers.Authorization?.ToString();
    return new HttpResponseMessage(HttpStatusCode.Accepted);
};
foreach (var criacao in new[] { true, false })
{
    Verificar(await AcessoService.SolicitarAsync(client, Dados(), criacao) == null, "HTTP 202");
    Verificar(rota == (criacao ? "/Chamado/SolicitarCriacaoUsuario" : "/Chamado/SolicitarRecuperacaoSenha"), "rota de solicitação");
    var json = JObject.Parse(corpo!);
    Verificar(json.Value<string>("nome") == "Maria" && json.Value<string>("email") == "maria@example.com" && json.Value<string>("login") == "maria", "corpo da solicitação");
    Verificar(json["tipoUsuarioSolicitadoId"] == null && json["senha"] == null && autorizacao == null, "solicitação anônima sem senha ou tipo");
}
dados = Dados(); dados.Email = "erro";
var antes = chamadas;
Verificar(await AcessoService.SolicitarAsync(client, dados, true) != null && chamadas == antes, "validação impede envio");
handler.Responder = request => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"errors\":{\"Email\":[\"E-mail recusado.\"]}}") });
Verificar((await AcessoService.SolicitarAsync(client, Dados(), true))!.Contains("E-mail recusado."), "erros de validação da API");
handler.Responder = request => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
Verificar((await AcessoService.SolicitarAsync(client, Dados(), true))!.Contains("confirme"), "indisponibilidade e resultado incerto");
handler.Responder = request => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
Verificar((await AcessoService.SolicitarAsync(client, Dados(), true))!.Contains("Muitas"), "limite de requisições");
handler.Responder = request => throw new HttpRequestException();
Verificar((await AcessoService.SolicitarAsync(client, Dados(), true))!.Contains("confirme"), "falha de conexão e possível duplicidade");
handler.Responder = async request =>
{
    rota = request.RequestUri!.AbsolutePath;
    corpo = await request.Content!.ReadAsStringAsync();
    autorizacao = request.Headers.Authorization?.ToString();
    return new HttpResponseMessage(HttpStatusCode.NoContent);
};
client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "token-de-teste");
Verificar(await AcessoService.AlterarSenhaAsync(client, "atual", "Abcdef1!", "Abcdef1!") == null, "senha HTTP 204");
var senhaJson = JObject.Parse(corpo!);
Verificar(rota == "/Usuario/AlterarMinhaSenha" && autorizacao == "Bearer token-de-teste" && senhaJson.Value<string>("senhaAtual") == "atual" && senhaJson.Value<string>("novaSenha") == "Abcdef1!", "contrato de senha");
foreach (var status in new[] { HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests, HttpStatusCode.ServiceUnavailable })
{
    handler.Responder = request => Task.FromResult(new HttpResponseMessage(status));
    Verificar(await AcessoService.AlterarSenhaAsync(client, "atual", "Abcdef1!", "Abcdef1!") != null, $"senha HTTP {status}");
}

client.DefaultRequestHeaders.Authorization = null;
async Task<ResultadoVersao> Versao(string texto, Version local)
{
    handler.Responder = request => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(texto) });
    return await VersaoService.VerificarAsync(client, local, TimeSpan.FromSeconds(1));
}
Verificar(await Versao("{\"versao\":\"1.10.0\"}", new Version(1, 9, 0)) == ResultadoVersao.AtualizacaoDisponivel, "comparação numérica");
Verificar(await Versao("{\"versao\":\"1.9.0\"}", new Version(1, 10, 0)) == ResultadoVersao.SemAtualizacao, "local maior");
Verificar(await Versao("{\"versao\":\"1.9.0\"}", new Version(1, 9, 0)) == ResultadoVersao.SemAtualizacao, "versões iguais");
foreach (var invalido in new[] { "{}", "não json", "{\"versao\":\"1.2\"}", "{\"versao\":\"1.2.3.4\"}", "{\"versao\":42}" })
    Verificar(await Versao(invalido, new Version(1, 0, 0)) == ResultadoVersao.Indisponivel, "versão inválida");
foreach (var status in new[] { HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests, HttpStatusCode.ServiceUnavailable })
{
    handler.Responder = request => Task.FromResult(new HttpResponseMessage(status));
    Verificar(await VersaoService.VerificarAsync(client, new Version(1, 0, 0), TimeSpan.FromSeconds(1)) == ResultadoVersao.Indisponivel, $"versão HTTP {status}");
}
handler.Responder = request => throw new HttpRequestException();
Verificar(await VersaoService.VerificarAsync(client, new Version(1, 0, 0), TimeSpan.FromSeconds(1)) == ResultadoVersao.Indisponivel, "versão indisponível");
handler.ResponderComCancelamento = async (request, cancelamento) => { await Task.Delay(TimeSpan.FromSeconds(5), cancelamento); return new HttpResponseMessage(HttpStatusCode.OK); };
var tarefa = VersaoService.VerificarAsync(client, new Version(1, 0, 0), TimeSpan.FromMilliseconds(50));
Verificar(!tarefa.IsCompleted, "consulta não bloqueia abertura");
Verificar(await tarefa == ResultadoVersao.Indisponivel, "timeout permite continuar");
Console.WriteLine($"{total} verificações concluídas.");

sealed class Simulador : HttpMessageHandler
{
    public Func<HttpRequestMessage, Task<HttpResponseMessage>> Responder { get; set; }
    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? ResponderComCancelamento { get; set; }
    public Simulador(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) => Responder = responder;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        ResponderComCancelamento != null ? ResponderComCancelamento(request, cancellationToken) : Responder(request);
}
