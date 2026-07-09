using System.Security.Cryptography.X509Certificates;
using DeuxNFe.DTOs;
using DFe.Classes.Entidades;
using DFe.Classes.Flags;
using DFe.Utils;
using NFe.Classes;
using NFe.Classes.Informacoes;
using NFe.Classes.Informacoes.Detalhe;
using NFe.Classes.Informacoes.Detalhe.Tributacao;
using NFe.Classes.Informacoes.Detalhe.Tributacao.Estadual;
using NFe.Classes.Informacoes.Detalhe.Tributacao.Estadual.Tipos;
using NFe.Classes.Informacoes.Detalhe.Tributacao.Federal;
using NFe.Classes.Informacoes.Detalhe.Tributacao.Federal.Tipos;
using NFe.Classes.Informacoes.Emitente;
using NFe.Classes.Informacoes.Identificacao;
using NFe.Classes.Informacoes.Identificacao.Tipos;
using NFe.Classes.Informacoes.Pagamento;
using NFe.Classes.Informacoes.Total;
using NFe.Classes.Informacoes.Transporte;
using NFe.Classes.Protocolo;
using NFe.Classes.Servicos.Tipos;
using NFe.Servicos;
using NFe.Utils;
using NFe.Utils.InformacoesSuplementares;
using NFe.Utils.NFe;
using QRCoder;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace DeuxNFe.Services;

public class ZeusFiscalService
{
    private readonly X509Certificate2 _certificado;
    private readonly ConfiguracaoServico _configuracao;
    private readonly string _csc;
    private readonly string _cscId;

    private readonly string _cnpj;
    private readonly string _xNome;
    private readonly string _xFant;
    private readonly string _ie;
    private readonly CRT _crt;
    private readonly enderEmit _enderEmit;
    private readonly Estado _estado;
    private readonly TipoAmbiente _tpAmb;
    private readonly int _serie;
    private readonly int _cfop;

    public ZeusFiscalService(IConfiguration configuration)
    {
        var base64Cert = configuration["CERTIFICADO_BASE64"] ?? "";
        var senhaCert  = configuration["CERTIFICADO_SENHA"]  ?? "";
        var certBytes  = Convert.FromBase64String(base64Cert);

        _certificado = X509CertificateLoader.LoadPkcs12(
            certBytes,
            senhaCert,
            X509KeyStorageFlags.Exportable);

        _csc   = configuration["NFe:CSC"]   ?? "";
        _cscId = configuration["NFe:CscId"] ?? "1";

        _cnpj  = configuration["Emitente:CNPJ"]  ?? "";
        _xNome = configuration["Emitente:xNome"] ?? "";
        _xFant = configuration["Emitente:xFant"] ?? "";
        _ie    = configuration["Emitente:IE"]    ?? "";
        _crt   = (configuration["Emitente:CRT"] ?? "1") == "1"
                     ? CRT.SimplesNacional
                     : CRT.RegimeNormal;

        var ufStr = configuration["Emitente:Endereco:UF"] ?? "RJ";
        _enderEmit = new enderEmit
        {
            xLgr    = configuration["Emitente:Endereco:xLgr"]    ?? "",
            nro     = configuration["Emitente:Endereco:nro"]      ?? "",
            xBairro = configuration["Emitente:Endereco:xBairro"]  ?? "",
            cMun    = long.Parse(configuration["Emitente:Endereco:cMun"] ?? "0"),
            xMun    = configuration["Emitente:Endereco:xMun"]    ?? "",
            UF      = Enum.Parse<Estado>(ufStr),
            CEP     = configuration["Emitente:Endereco:CEP"]     ?? ""
        };

        _estado = Enum.Parse<Estado>(configuration["NFe:Estado"] ?? "RJ");
        _tpAmb  = (configuration["NFe:Ambiente"] ?? "Homologacao") == "Producao"
                      ? TipoAmbiente.Producao
                      : TipoAmbiente.Homologacao;
        _serie  = int.Parse(configuration["NFe:Serie"] ?? "1");
        _cfop   = int.Parse(configuration["NFe:CFOP"]  ?? "5102");

        _configuracao = new ConfiguracaoServico
        {
            tpAmb               = _tpAmb,
            cUF                 = _estado,
            ModeloDocumento     = ModeloDocumento.NFCe,
            VersaoNFeAutorizacao = VersaoServico.Versao400,
            ValidarSchemas      = false,
            SalvarXmlServicos   = false,
            DiretorioSalvarXml  = "",
            Certificado = new ConfiguracaoCertificado
            {
                TipoCertificado   = TipoCertificado.A1ByteArray,
                ArrayBytesArquivo = certBytes,
                Senha             = senhaCert
            }
        };

        QuestPDF.Settings.License = LicenseType.Community;
    }

    public Task<NfceResultadoDTO> EmitirAsync(PedidoNfceDTO pedido)
    {
        var nfe = BuildNfe(pedido);

        nfe = nfe.Assina(_configuracao, _certificado);

        var servicos = new ServicosNFe(_configuracao, _certificado);
        var retorno  = servicos.NFeAutorizacao(
            pedido.NfNumero,
            IndicadorSincronizacao.Sincrono,
            [nfe]);

        var cStat   = retorno.Retorno.protNFe?.infProt?.cStat ?? retorno.Retorno.cStat;
        var xMotivo = retorno.Retorno.protNFe?.infProt?.xMotivo ?? retorno.Retorno.xMotivo;

        if (cStat != 100)
            throw new InvalidOperationException($"SEFAZ rejeitou NFC-e: {cStat} – {xMotivo}");

        var qrCodeUrl = nfe.infNFeSupl!
            .ObterUrlQrCode(nfe, VersaoQrCode.QrCodeVersao2, _cscId, _csc);

        var proc = new nfeProc
        {
            versao  = "4.00",
            NFe     = nfe,
            protNFe = retorno.Retorno.protNFe!
        };

        var xml      = proc.ObterXmlString();
        var pdfBytes = GerarDanfce(nfe, retorno.Retorno.protNFe!, qrCodeUrl);

        return Task.FromResult(new NfceResultadoDTO(
            xml,
            Convert.ToBase64String(pdfBytes),
            qrCodeUrl));
    }

    private NFe.Classes.NFe BuildNfe(PedidoNfceDTO pedido)
    {
        var cNF        = new Random().Next(10000000, 99999999).ToString();
        var agora      = DateTimeOffset.Now;
        var vProdTotal = pedido.Itens.Sum(i => Math.Round(i.Quantidade * i.PrecoUnitario, 2));

        var detList = pedido.Itens.Select((item, idx) =>
        {
            var vProd = Math.Round(item.Quantidade * item.PrecoUnitario, 2);
            return new det
            {
                nItem = idx + 1,
                prod = new prod
                {
                    cProd    = item.Codigo,
                    xProd    = item.Descricao,
                    NCM      = item.Ncm,
                    CFOP     = _cfop,
                    uCom     = item.Unidade,
                    qCom     = item.Quantidade,
                    vUnCom   = item.PrecoUnitario,
                    vProd    = vProd,
                    cEAN     = "SEM GTIN",
                    cEANTrib = "SEM GTIN",
                    uTrib    = item.Unidade,
                    qTrib    = item.Quantidade,
                    vUnTrib  = item.PrecoUnitario,
                    indTot   = IndicadorTotal.ValorDoItemCompoeTotalNF
                },
                imposto = new imposto
                {
                    ICMS = new ICMS
                    {
                        TipoICMS = new ICMSSN102
                        {
                            orig  = OrigemMercadoria.OmNacional,
                            CSOSN = Csosnicms.Csosn102
                        }
                    },
                    PIS = new PIS
                    {
                        TipoPIS = new PISNT { CST = CSTPIS.pis07 }
                    },
                    COFINS = new COFINS
                    {
                        TipoCOFINS = new COFINSNT { CST = CSTCOFINS.cofins07 }
                    }
                }
            };
        }).ToList();

        var nfe = new NFe.Classes.NFe
        {
            infNFe = new infNFe
            {
                versao = "4.00",
                ide = new ide
                {
                    cUF     = _estado,
                    cNF     = cNF,
                    natOp   = "VENDA",
                    mod     = ModeloDocumento.NFCe,
                    serie   = _serie,
                    nNF     = pedido.NfNumero,
                    dhEmi   = agora,
                    tpNF    = TipoNFe.tnSaida,
                    cMunFG  = _enderEmit.cMun,
                    tpImp   = TipoImpressao.tiNFCe,
                    tpEmis  = TipoEmissao.teNormal,
                    tpAmb   = _tpAmb,
                    finNFe  = FinalidadeNFe.fnNormal,
                    indFinal = ConsumidorFinal.cfConsumidorFinal,
                    indPres  = PresencaComprador.pcPresencial,
                    procEmi  = ProcessoEmissao.peAplicativoContribuinte,
                    verProc  = "1.0"
                },
                emit = new emit
                {
                    CNPJ      = _cnpj,
                    xNome     = _xNome,
                    xFant     = _xFant,
                    IE        = _ie,
                    CRT       = _crt,
                    enderEmit = _enderEmit
                },
                det   = detList,
                total = new total
                {
                    ICMSTot = new ICMSTot
                    {
                        vBC     = 0,
                        vICMS   = 0,
                        vBCST   = 0,
                        vST     = 0,
                        vProd   = Math.Round(vProdTotal, 2),
                        vFrete  = 0,
                        vSeg    = 0,
                        vDesc   = 0,
                        vII     = 0,
                        vIPI    = 0,
                        vPIS    = 0,
                        vCOFINS = 0,
                        vOutro  = 0,
                        vNF     = Math.Round(pedido.ValorTotal, 2)
                    }
                },
                transp = new transp
                {
                    modFrete = ModalidadeFrete.mfSemFrete
                },
                pag =
                [
                    new pag
                    {
                        detPag =
                        [
                            new detPag
                            {
                                tPag = (FormaPagamento)(int)pedido.FormaPagamento,
                                vPag = pedido.ValorTotal
                            }
                        ]
                    }
                ]
            },
            infNFeSupl = new infNFeSupl
            {
                qrCode   = "",
                urlChave = ""
            }
        };

        return nfe;
    }

    private byte[] GerarDanfce(NFe.Classes.NFe nfe, protNFe prot, string qrCodeUrl)
    {
        var inf    = nfe.infNFe;
        var chave  = inf.Id?.Substring(3) ?? "";
        var nProt  = prot.infProt?.nProt.ToString() ?? "";
        var dhProt = prot.infProt?.dhRecbto.ToString("dd/MM/yyyy HH:mm:ss") ?? "";
        var qrBytes = GerarQrCodePng(qrCodeUrl);

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(80, PageSizes.A4.Height, Unit.Millimetre);
                page.Margin(4, Unit.Millimetre);
                page.DefaultTextStyle(t => t.FontSize(7).FontFamily("Arial"));

                page.Content().Column(col =>
                {
                    col.Item().AlignCenter().Text(inf.emit.xNome).Bold().FontSize(9);
                    col.Item().AlignCenter().Text($"CNPJ: {FormatCnpj(inf.emit.CNPJ)}");
                    col.Item().AlignCenter().Text($"IE: {inf.emit.IE}");
                    col.Item().AlignCenter().Text(
                        $"{_enderEmit.xLgr}, {_enderEmit.nro} – {_enderEmit.xBairro} – {_enderEmit.xMun}/{_enderEmit.UF}");

                    col.Item().PaddingVertical(2).LineHorizontal(0.5f);
                    col.Item().AlignCenter().Text("NOTA FISCAL DO CONSUMIDOR ELETRÔNICA").Bold();
                    col.Item().AlignCenter().Text($"Nº {inf.ide.nNF:D9}   Série {inf.ide.serie:D3}");
                    col.Item().AlignCenter().Text(inf.ide.dhEmi.ToString("dd/MM/yyyy HH:mm:ss"));
                    col.Item().PaddingVertical(2).LineHorizontal(0.5f);

                    col.Item().Text("ITENS").Bold();
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(3);
                            c.RelativeColumn(1);
                            c.RelativeColumn(1);
                            c.RelativeColumn(1);
                        });

                        table.Header(h =>
                        {
                            h.Cell().Text("Descrição").Bold();
                            h.Cell().AlignRight().Text("Qtd").Bold();
                            h.Cell().AlignRight().Text("V.Unit").Bold();
                            h.Cell().AlignRight().Text("Total").Bold();
                        });

                        foreach (var item in inf.det)
                        {
                            table.Cell().Text(item.prod.xProd);
                            table.Cell().AlignRight().Text(item.prod.qCom.ToString("N3"));
                            table.Cell().AlignRight().Text(item.prod.vUnCom.ToString("N2"));
                            table.Cell().AlignRight().Text(item.prod.vProd.ToString("N2"));
                        }
                    });

                    col.Item().PaddingVertical(2).LineHorizontal(0.5f);

                    col.Item().Row(row =>
                    {
                        row.RelativeItem().Text("TOTAL R$").Bold();
                        row.RelativeItem().AlignRight().Text(inf.total.ICMSTot.vNF.ToString("N2")).Bold();
                    });

                    col.Item().PaddingVertical(1);

                    foreach (var pagItem in inf.pag)
                    foreach (var dp in pagItem.detPag)
                    {
                        col.Item().Row(row =>
                        {
                            row.RelativeItem().Text(dp.tPag.ToString());
                            row.RelativeItem().AlignRight().Text(dp.vPag.ToString("N2"));
                        });
                    }

                    col.Item().PaddingVertical(2).LineHorizontal(0.5f);

                    if (qrBytes.Length > 0)
                        col.Item().AlignCenter().Image(qrBytes).FitWidth();

                    col.Item().PaddingVertical(1);
                    col.Item().AlignCenter().Text("CHAVE DE ACESSO").Bold().FontSize(6);
                    col.Item().AlignCenter().Text(FormatChave(chave)).FontSize(6);
                    col.Item().PaddingVertical(1).LineHorizontal(0.5f);
                    col.Item().Text($"Protocolo: {nProt}").FontSize(6);
                    col.Item().Text($"Autorização: {dhProt}").FontSize(6);

                    if (_tpAmb == TipoAmbiente.Homologacao)
                        col.Item().PaddingTop(4).AlignCenter()
                            .Text("EMITIDA EM AMBIENTE DE HOMOLOGAÇÃO – SEM VALOR FISCAL")
                            .Bold().FontSize(6);
                });
            });
        }).GeneratePdf();
    }

    private static byte[] GerarQrCodePng(string conteudo)
    {
        try
        {
            using var gen  = new QRCodeGenerator();
            var data       = gen.CreateQrCode(conteudo, QRCodeGenerator.ECCLevel.M);
            using var code = new PngByteQRCode(data);
            return code.GetGraphic(4);
        }
        catch
        {
            return [];
        }
    }

    private static string FormatCnpj(string cnpj)
    {
        if (cnpj?.Length != 14) return cnpj ?? "";
        return $"{cnpj[..2]}.{cnpj[2..5]}.{cnpj[5..8]}/{cnpj[8..12]}-{cnpj[12..]}";
    }

    private static string FormatChave(string chave)
    {
        if (chave?.Length != 44) return chave ?? "";
        return string.Join(" ", Enumerable.Range(0, 11).Select(i => chave.Substring(i * 4, 4)));
    }
}
