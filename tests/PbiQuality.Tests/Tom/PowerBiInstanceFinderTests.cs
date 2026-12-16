using System.Text;
using PbiQuality.Core;
using PbiQuality.Tom;

namespace PbiQuality.Tests.Tom;

public class PowerBiInstanceFinderTests
{
    [Theory]
    [InlineData(
        @"""C:\Program Files\Microsoft Power BI Desktop\bin\msmdsrv.exe"" -c -n ""AnalysisServicesWorkspace_abc"" -s ""C:\Users\u\AppData\Local\Microsoft\Power BI Desktop\AnalysisServicesWorkspaces\AnalysisServicesWorkspace_abc\Data""",
        @"C:\Users\u\AppData\Local\Microsoft\Power BI Desktop\AnalysisServicesWorkspaces\AnalysisServicesWorkspace_abc\Data")]
    [InlineData(
        @"msmdsrv.exe -c -s ""C:\Users\u\Microsoft\Power BI Desktop Store App\AnalysisServicesWorkspaces\AnalysisServicesWorkspace_x\Data\""",
        @"C:\Users\u\Microsoft\Power BI Desktop Store App\AnalysisServicesWorkspaces\AnalysisServicesWorkspace_x\Data")]
    [InlineData(@"msmdsrv.exe -c -s C:\ws\Data -n x", @"C:\ws\Data")]
    [InlineData(
        @"msmdsrv.exe -c -s ""C:\Users\Data Analyst\Microsoft\Power BI Desktop Store App\AnalysisServicesWorkspaces\W_1\Data""",
        @"C:\Users\Data Analyst\Microsoft\Power BI Desktop Store App\AnalysisServicesWorkspaces\W_1\Data")]
    public void Parses_workspace_data_dir(string commandLine, string expected) =>
        Assert.Equal(expected, PowerBiInstanceFinder.ParseWorkspaceDataDir(commandLine));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("msmdsrv.exe -c")]
    [InlineData(@"msmdsrv.exe -c x-s C:\ws\Data")] // "-s" must be its own argument
    [InlineData(@"msmdsrv.exe -c -s C:\ws\Config")] // not a workspace Data folder
    public void Workspace_data_dir_missing(string? commandLine) =>
        Assert.Null(PowerBiInstanceFinder.ParseWorkspaceDataDir(commandLine));

    [Fact]
    public void Parses_utf16_port_file() =>
        Assert.Equal(52123, PowerBiInstanceFinder.ParsePortFile(Encoding.Unicode.GetBytes("52123")));

    [Fact]
    public void Parses_utf8_port_file_with_newline() =>
        Assert.Equal(52123, PowerBiInstanceFinder.ParsePortFile(Encoding.UTF8.GetBytes("52123\r\n")));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("99999")]
    public void Rejects_invalid_port_file(string content) =>
        Assert.Null(PowerBiInstanceFinder.ParsePortFile(Encoding.UTF8.GetBytes(content)));

    [Theory]
    [InlineData("Vendas - Power BI Desktop", "Vendas")]
    [InlineData("projeto", "projeto")] // recent Desktop versions show only the file name
    [InlineData("Vendas 2024 - v2 - Power BI Desktop", "Vendas 2024 - v2")]
    [InlineData("Vendas* - Power BI Desktop", "Vendas")]
    [InlineData("Power BI Desktop", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Parses_window_title(string? title, string? expected) =>
        Assert.Equal(expected, PowerBiInstanceFinder.ParseWindowTitle(title));

    [Theory]
    [InlineData(@"""C:\Program Files\Microsoft Power BI Desktop\bin\PBIDesktop.exe"" ""C:\Relatórios\Vendas 2024.pbix""", @"C:\Relatórios\Vendas 2024.pbix")]
    [InlineData(@"""C:\x\PBIDesktop.exe"" C:\r\Painel.pbip", @"C:\r\Painel.pbip")]
    [InlineData(@"""C:\x\PBIDesktop.exe""", null)]
    [InlineData(null, null)]
    public void Parses_opened_file(string? commandLine, string? expected) =>
        Assert.Equal(expected, PowerBiInstanceFinder.ParseOpenedFile(commandLine));

    [Fact]
    public void Display_name_prefers_window_title_then_file()
    {
        Assert.Equal("Vendas", new PowerBiInstance(1, "Vendas", @"C:\r\Outro.pbix").DisplayName);
        Assert.Equal("Outro", new PowerBiInstance(1, null, @"C:\r\Outro.pbix").DisplayName);
        Assert.Equal("(arquivo sem nome)", new PowerBiInstance(1, null, null).DisplayName);
        Assert.Equal("(processo sem janela do Power BI)", new PowerBiInstance(1, null, null, HasDesktopWindow: false).DisplayName);
        Assert.Equal("localhost:52123", new PowerBiInstance(52123, null, null).Server);
    }
}
