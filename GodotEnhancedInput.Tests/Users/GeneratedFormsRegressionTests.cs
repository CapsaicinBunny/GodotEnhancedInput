using System.Linq;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Script answers that generation changed and the owner's Step 4 review restored to what the hand-written forms gave at
/// 412ac615 (every parity row and every hostile-argument call compared between the two).
/// </summary>
[Collection("Godot")]
public sealed class GeneratedFormsRegressionTests
{
    private static string[] Errors(System.Action call)
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try { call(); }
        finally { OS.RemoveLogger(log); }
        return log.Entries.Where(e => e.OnMainThread).Select(e => e.Message).ToArray();
    }

    [Fact]
    public void ContextPriority_OnAClosedUser_IsAQuery_AnsweredAsCSharpAnswersIt()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var game = Make.Context("game", Make.Bind(Make.Action("jump"), InputSource.Nothing()));
            user.PushContext(game);
            Assert.Equal(0, user.Call("get_context_priority", game).AsInt32());
            user.Close();
            Assert.Null(user.GetContextPriority(game));
            Variant answer = default;
            Assert.Empty(Errors(() => answer = user.Call("get_context_priority", game)));
            Assert.Equal(Variant.Type.Nil, answer.VariantType);
        }
        finally { host.Free(); }
    }
}
