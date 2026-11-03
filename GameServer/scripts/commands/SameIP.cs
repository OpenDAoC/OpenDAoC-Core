using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.Commands
{
    [Cmd(
         "&sameip",
         ePrivLevel.GM,
         "Find players who share the same IP",
         "/sameip")]
    public class MultiIPCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand( GameClient client, string[] args )
        {
            uint count = 0;
            List<string> output = [];

            foreach( var group in ClientService.Instance.GetClients().GroupBy( cl => cl.TcpEndpointAddress ) )
            {
                if( group.Count() >= 2 && group.All( cl => cl.Account.PrivLevel == (uint) ePrivLevel.Player ) )
                {
                    output.Add( $"Same IP violation - IP: {group.Key}" );

                    foreach( (int index, GameClient cl) in group.Index() )
                    {
                        string name = cl.Player?.Name ?? "Entering game...";
                        output.Add( $"Acc {index + 1}: {cl.Account.Name} ({name}  L{cl.Player?.Level} {cl.Player?.CharacterClass.Name} in {cl.Player?.CurrentZone.Description})" );
                    }

                    ++count;
                    output.Add( "\n" );
                }
            }

            if( output.Count > 0 )
            {
                output.RemoveAt( output.Count - 1 );
                client.Out.SendCustomTextWindow( $"{count} multi-IPs found", output );
            }

            DisplayMessage( client, $"{count} multi-IPs found." );
        }
    }
}
