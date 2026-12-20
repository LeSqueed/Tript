// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Xunit;

namespace Tript.App.Tests;

public sealed class AppOptionsTests
{
    [Fact]
    public void Parse_ReadsAnExplicitControlPort()
    {
        var options = AppOptions.Parse(["--control-port", "9003"]);

        Assert.NotNull(options);
        Assert.Equal(9003, options.ControlPort);
    }

    [Theory]
    [InlineData("--control-port", "abc")]
    [InlineData("--control-port", "-1")]
    [InlineData("--control-port", "80.5")]
    public void Parse_RefusesAPortThatIsNotANumber(string option, string value)
    {
        var error = new StringWriter();

        Assert.Null(AppOptions.Parse([option, value, "--fake-recorder"], error));

        Assert.Contains($"invalid value '{value}' for {option}", error.ToString());
        Assert.DoesNotContain("unknown argument", error.ToString());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("70000")]
    public void Parse_RefusesAPortOutOfRange(string value)
    {
        Assert.Throws<ArgumentException>(() => AppOptions.Parse(["--control-port", value]));
    }

    [Fact]
    public void Parse_LeavesTheControlSocketOffUnlessTheCallerAsks()
    {
        Assert.False(AppOptions.Parse(["--fake-recorder"])!.ControlSocket);
        Assert.True(AppOptions.Parse(["--fake-recorder"], TextWriter.Null, controlSocket: true)!.ControlSocket);
    }

    [Theory]
    [InlineData("--web-ui")]
    [InlineData("--control-socket")]
    [InlineData("--web-root")]
    [InlineData("--ui-port")]
    [InlineData("--content-port")]
    public void Parse_HasNoFlagForTheRemovedServersOrTheControlSocket(string flag)
    {
        var error = new StringWriter();

        Assert.Null(AppOptions.Parse([flag, "9001"], error));
        Assert.Contains($"unknown argument '{flag}'", error.ToString());
    }
}
