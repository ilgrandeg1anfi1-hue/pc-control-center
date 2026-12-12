using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Pcc;
using Pcc.Agents;
using Pcc.Auth;
using Pcc.Core;

public class TerminalTests
{
    /// A terminal answers only the session that opened it; another one (a new sign-in included) must take it over with the password;
    /// signing out closes the terminals of that session only, and their processes with them.
    [Fact]
    public void A_terminal_belongs_to_the_session_that_opened_it()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var terms = new Terminals(new Db(Path.Combine(dir, "t.db")), new Hub());
        var a = terms.Open("cmd", dir, 80, 24, "sessiona");
        var b = terms.Open("cmd", dir, 80, 24, "sessionb");
        try
        {
            Assert.True(Terminals.CanAttach(a, "sessiona"));
            Assert.False(Terminals.CanAttach(a, "sessionb"));
            Assert.False(Terminals.CanAttach(a, null));
            Assert.Contains($"\"id\":{a.Id},", Mine("sessiona"));
            Assert.DoesNotContain($"\"id\":{b.Id},", Mine("sessiona"));
            Assert.Equal(1, terms.CloseOwnedBy(["sessiona"]));
            Assert.Null(terms.Get(a.Id));
            Assert.NotNull(terms.Get(b.Id)); // another session's terminal stays
            Assert.Equal(0, terms.CloseOwnedBy(["nobody"]));
        }
        finally { terms.Close(a.Id); terms.Close(b.Id); }

        // the terminals listed as the caller's own
        string Mine(string owner) => string.Join(",", System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(terms.List(owner)))!.AsArray()
            .Where(t => (bool)t!["mine"]!).Select(t => t!.ToJsonString()));
    }

    /// In a helper, who calls comes from the headers the service sets (its pipe answers only the service); in-process, from the cookie.
    [Fact]
    public void The_caller_is_read_from_the_service_in_a_helper()
    {
        var sp = new ServiceCollection().AddSingleton(new Options("user", Path.GetTempPath(), 0, "")).BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = sp };
        ctx.Request.Headers["X-PCC-Session"] = "abc123";
        ctx.Request.Headers["X-PCC-Confirmed"] = "1";
        Assert.Equal(("abc123", true), AuthApi.Caller(ctx));
        var none = new DefaultHttpContext { RequestServices = sp };
        Assert.Equal((null, false), AuthApi.Caller(none));
    }
}
