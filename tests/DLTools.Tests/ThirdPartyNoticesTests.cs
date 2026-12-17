using System.IO;
using Xunit;

namespace DLTools.Tests;

public class ThirdPartyNoticesTests
{
    [Fact]
    public void BuildOutput_ContainsThirdPartyNoticesWithFullMitText()
    {
        // 主程序把 THIRD-PARTY-NOTICES.md 声明为复制到输出/发布目录的内容文件，经项目引用随之复制到测试输出；
        // 缺失说明 csproj 的配置被删，安装包将不再附带 MIT 许可
        var path = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.md");
        Assert.True(File.Exists(path), $"构建输出缺少第三方许可声明：{path}");
        var text = File.ReadAllText(path);
        Assert.Contains("github-fast-download", text);
        Assert.Contains("Permission is hereby granted, free of charge", text);
        Assert.Contains("The above copyright notice and this permission notice shall be included", text);
    }
}
