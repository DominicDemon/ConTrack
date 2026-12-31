using System.Runtime.CompilerServices;
using ContractManagement.Application.Features.Contracts.Signing;
using ContractManagement.Infrastructure.Files;
using ContractManagement.Infrastructure.Persistence.Master;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace ContractManagement.Tests.Infrastructure;

public sealed class SigningSlotsTests
{
    // A contract with its appendix 1 in the same file: page 1 ends the contract, page 2 the appendix, each with a signature block.
    private static byte[] ContractWithAppendix(bool appendixBlock = true, string customerLabel = "ĐẠI DIỆN BÊN A")
    {
        RuntimeHelpers.RunClassConstructor(typeof(InternalSigningService).TypeHandle);
        using var document = new PdfDocument();
        var font = new XFont("Arial", 11, XFontStyleEx.Regular);
        var bold = new XFont("Arial", 11, XFontStyleEx.Bold);
        void Text(XGraphics g, string text, double x, double y, XFont f) => g.DrawString(text, f, XBrushes.Black, x, y);
        void Block(XGraphics g)
        {
            Text(g, customerLabel, 70, 600, bold);
            Text(g, "ĐẠI DIỆN BÊN B", 370, 600, bold);
            Text(g, "(Ký, ghi rõ họ tên)", 75, 616, font);
            Text(g, "(Ký, ghi rõ họ tên)", 375, 616, font);
            Text(g, "Trần Thị Bình", 80, 700, bold);
            Text(g, "Nguyễn Văn An", 380, 700, bold);
        }
        var contract = document.AddPage();
        using (var g = XGraphics.FromPdfPage(contract))
        {
            // The parties section names the representatives too; that is no place to sign.
            Text(g, "Đại diện bên B: Nguyễn Văn An", 60, 80, font);
            Text(g, "ĐẠI DIỆN BÊN B: ÔNG NGUYỄN VĂN AN", 60, 100, font);
            Block(g);
        }
        var appendix = document.AddPage();
        using (var g = XGraphics.FromPdfPage(appendix))
        {
            Text(g, "PHỤ LỤC 1", 260, 80, bold);
            if (appendixBlock)
                Block(g);
        }
        using var stream = new MemoryStream();
        document.Save(stream, closeStream: false);
        return stream.ToArray();
    }

    // The slot stored when signing started: the last block, found with the signer's name.
    private static readonly PdfSignaturePlacement Stored = new(2, 330, 630, 190, 54);

    [Fact]
    public void Finds_the_signature_block_of_the_contract_besides_that_of_its_appendix()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var slots = InternalSigningService.SigningSlots(ContractWithAppendix(), InternalSigningService.CompanyLabel, Stored);

        Assert.Equal([2, 1], slots.Select(s => s.PageNumber));
        var contract = slots[1];
        // In the company's column, between "(Ký, ghi rõ họ tên)" and the name: not over the parties section.
        Assert.InRange(contract.X + contract.Width / 2, 380, 500);
        Assert.InRange(contract.Y, 616, 700 - contract.Height + 12);
    }

    [Fact]
    public void Each_party_gets_its_own_column()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var customer = InternalSigningService.SigningSlots(
            ContractWithAppendix(),
            InternalSigningService.CustomerLabel,
            Stored with
            {
                X = 40,
            }
        );

        Assert.Equal(2, customer.Count);
        Assert.InRange(customer[1].X + customer[1].Width / 2, 80, 200);
    }

    [Fact]
    public void A_label_read_without_its_spaces_is_still_found()
    {
        if (!OperatingSystem.IsWindows())
            return;

        // OnlyOffice writes no space characters, so the words of a label may be read as one.
        var customer = InternalSigningService.SigningSlots(
            ContractWithAppendix(customerLabel: "ĐẠIDIỆN BÊN A"),
            InternalSigningService.CustomerLabel,
            Stored with
            {
                X = 40,
            }
        );

        Assert.Equal([2, 1], customer.Select(s => s.PageNumber));
    }

    [Fact]
    public void A_file_with_one_signature_block_is_signed_once()
    {
        if (!OperatingSystem.IsWindows())
            return;

        // Only the contract has a block (page 1), and it is the stored one.
        var slots = InternalSigningService.SigningSlots(
            ContractWithAppendix(appendixBlock: false),
            InternalSigningService.CompanyLabel,
            Stored with
            {
                PageNumber = 1,
            }
        );

        Assert.Single(slots);
    }

    [Fact]
    public void One_signature_is_stamped_into_every_block()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var stamps = new List<PdfSignaturePlacement>();
        var signed = InternalSigningService.StampAll(
            new RecordingStamper(stamps),
            ContractWithAppendix(),
            [1],
            InternalSigningService.CompanyLabel,
            Stored
        );

        Assert.Equal([2, 1], stamps.Select(s => s.PageNumber));
        Assert.NotEmpty(signed);
    }

    private sealed class RecordingStamper(List<PdfSignaturePlacement> stamps) : IElectronicSigningPdfService
    {
        public byte[] StampSignature(byte[] sourcePdf, byte[] signaturePng, PdfSignaturePlacement placement)
        {
            stamps.Add(placement);
            return sourcePdf;
        }
    }
}
