using Bam.DependencyInjection;
using Bam.Logging;
using Bam.Test;

namespace Bam.Data.Repositories.Tests
{
    /// <summary>
    /// IpcMessage implements bam.base's IIpcMessage, so it can be returned from <see cref="Ipc.CreateMessage"/>.
    /// </summary>
    [UnitTestMenu("IpcMessage Should", Selector = "ipcm")]
    public class IpcMessageShould : UnitTestMenuContainer
    {
        public IpcMessageShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
        {
        }

        [UnitTest]
        public void ImplementIIpcMessage()
        {
            When.A<Type>("IpcMessage is checked against bam.base's IIpcMessage contract",
                () => typeof(IpcMessage),
                type => new IpcMessageContractOutcome(typeof(IIpcMessage).IsAssignableFrom(type), typeof(ILoggable).IsAssignableFrom(type)))
                .TheTest
                .ShouldPass<IpcMessageContractOutcome>((because, outcome) =>
                {
                    because.ItsTrue("IpcMessage implements IIpcMessage", outcome.ImplementsIIpcMessage);
                    because.ItsTrue("IpcMessage is still ILoggable", outcome.IsLoggable);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        private sealed record IpcMessageContractOutcome(bool ImplementsIIpcMessage, bool IsLoggable);
    }
}
