using System.Security.Cryptography.X509Certificates;
using DeuxNFe.DTOs;
using DFe.Classes.Flags;
using DFe.Classes.Entidades; // Necessário para Estado
using NFe.Classes.Informacoes.Emitente;
using NFe.Servicos;
using NFe.Utils.NFe;
using DFe.Utils; // Necessário para assinaturas e configurações

namespace DeuxNFe.Services;

public class ZeusFiscalService
{
    private readonly X509Certificate2 _certificado;
    private readonly ConfiguracaoServico _configuracao;

    public ZeusFiscalService(IConfiguration configuration)
    {
        var base64Cert = configuration["CERTIFICADO_BASE64"] ?? "";
        var senhaCert = configuration["CERTIFICADO_SENHA"] ?? "";

        // CORREÇÃO SYSLIB0057: No .NET 10, usamos o X509CertificateLoader
        _certificado = X509CertificateLoader.LoadPkcs12(
            Convert.FromBase64String(base64Cert), 
            senhaCert, 
            X509KeyStorageFlags.Exportable);

        _configuracao = new ConfiguracaoServico
        {
            tpAmb = TipoAmbiente.Homologacao,
            cUF = Estado.RJ,
            ModeloDocumento = ModeloDocumento.NFCe,
            Certificado = new CertificadoConfig { Certificado = _certificado },
            IdToken = 1, 
            CSC = "SEU_CODIGO_CSC_AQUI"
        };
    }
    // ... restante do código
}