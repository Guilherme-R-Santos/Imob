using System.Net;
using System.Net.Http;
using System.Text;
using Newtonsoft.Json;

namespace Imob.Services
{
    public static class AutenticacaoService
    {
        public static HttpClient CriarCliente(Uri baseAddress) => new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = baseAddress
        };

        public static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string login, string senha)
        {
            var endereco = client.BaseAddress;
            if (endereco == null || (endereco.Scheme != Uri.UriSchemeHttps &&
                !(endereco.Scheme == Uri.UriSchemeHttp && endereco.IsLoopback)))
                throw new InvalidOperationException("A API deve usar HTTPS, exceto em desenvolvimento local.");

            using var request = new HttpRequestMessage(HttpMethod.Post, "Usuario/Login")
            {
                Content = new StringContent(JsonConvert.SerializeObject(new { login, senha }), Encoding.UTF8, "application/json")
            };
            return await client.SendAsync(request);
        }

        public static string ValidarCampos(string login, string senha) =>
            string.IsNullOrWhiteSpace(login) || string.IsNullOrWhiteSpace(senha)
                ? "Informe o usuário e a senha."
                : null;

        public static string MensagemErro(HttpStatusCode status) => status switch
        {
            HttpStatusCode.BadRequest => "Não foi possível processar o login. Verifique os dados informados e a configuração HTTPS da API.",
            HttpStatusCode.Unauthorized => "Usuário ou senha incorretos, ou usuário inativo.",
            HttpStatusCode.TooManyRequests => "Muitas tentativas de login. Aguarde pelo menos um minuto antes de tentar novamente.",
            _ => $"Não foi possível autenticar. A API retornou HTTP {(int)status}."
        };
    }
}
