// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App.Ipc;
using Xunit;

namespace Tript.App.Tests;

public class IpcOriginTests
{
    [Fact]
    public void NoOriginHeader_IsAdmitted() =>
        Assert.True(IpcServer.AdmitsOrigin(null));

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("http://localhost:8892")]
    [InlineData("http://127.0.0.1:8892")]
    [InlineData("https://evil.example")]
    [InlineData("http://localhost:3000")]
    public void AnyOriginHeader_IsRefused(string origin) =>
        Assert.False(IpcServer.AdmitsOrigin(origin));
}
