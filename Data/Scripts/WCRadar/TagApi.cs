using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game;
using Sandbox.ModAPI;
using VRage;
using VRage.Game.Entity;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WCRadar
{
    //Lets other client mods put short tags in front of contact labels.  See "API Client/WcRadarTagApi.cs" for the client side
    internal class TagApi
    {
        internal const long Channel = 2957590632;
        internal const string RequestMessage = "WCRadar.TagApi.Request";
        private readonly Dictionary<string, Func<IMyEntity, long, bool, MyTuple<string, MyRelationsBetweenPlayers?, Color?>>> providers = new Dictionary<string, Func<IMyEntity, long, bool, MyTuple<string, MyRelationsBetweenPlayers?, Color?>>>();
        private readonly HashSet<string> failed = new HashSet<string>();
        private Dictionary<string, Delegate> api;

        internal void Load()
        {
            api = new Dictionary<string, Delegate>
            {
                ["RegisterTagProvider"] = new Action<string, Func<IMyEntity, long, bool, MyTuple<string, MyRelationsBetweenPlayers?, Color?>>>((key, provider) => { if (!failed.Contains(key)) providers[key] = provider; }),
                ["UnregisterTagProvider"] = new Action<string>(key => providers.Remove(key)),
            };
            MyAPIGateway.Utilities.RegisterMessageHandler(Channel, OnMessage);
            MyAPIGateway.Utilities.SendModMessage(Channel, api);
        }

        internal void Unload()
        {
            MyAPIGateway.Utilities.UnregisterMessageHandler(Channel, OnMessage);
            providers.Clear();
        }

        //Resend the API to clients that loaded after us
        private void OnMessage(object obj)
        {
            if (obj as string == RequestMessage)
                MyAPIGateway.Utilities.SendModMessage(Channel, api);
        }

        internal List<MyTuple<string, MyRelationsBetweenPlayers?, Color?>> GetTags(IMyEntity entity, long owner, bool isThreat)
        {
            List<MyTuple<string, MyRelationsBetweenPlayers?, Color?>> tags = null;
            foreach (var provider in providers)
            {
                try
                {
                    var tag = provider.Value(entity, owner, isThreat);
                    if (string.IsNullOrWhiteSpace(tag.Item1))
                        continue;
                    if (tags == null)
                        tags = new List<MyTuple<string, MyRelationsBetweenPlayers?, Color?>>();
                    tag.Item1 = tag.Item1.Replace("<", "").Replace("\n", "").Truncate(8); //Keep it from breaking label markup or layout
                    tags.Add(tag);
                }
                catch (Exception e)
                {
                    MyLog.Default.Error($"[WC Radar] Tag provider {provider.Key} threw and was removed {e}");
                    failed.Add(provider.Key);
                }
            }
            foreach (var key in failed) //Stays blocked for the session, as clients re-register whenever the API is resent
                providers.Remove(key);
            return tags;
        }
    }

    public partial class Session
    {
        //Each tag in its own color, then back to the label color.  With no tag color, use the player's radar color for the tag's relationship
        internal static string TagMarkup(ContactInfo contact, Color labelColor)
        {
            if (contact.tags == null)
                return "";
            var s = Settings.Instance;
            var sb = new StringBuilder();
            foreach (var tag in contact.tags)
            {
                var r = tag.Item2;
                var c = tag.Item3 ?? (r == MyRelationsBetweenPlayers.Enemies ? s.enemyColor : r == MyRelationsBetweenPlayers.Neutral ? s.neutralColor : r != null ? s.friendlyColor : labelColor);
                sb.Append($"<color={c.R}, {c.G}, {c.B}>{tag.Item1} ");
            }
            sb.Append($"<color={labelColor.R}, {labelColor.G}, {labelColor.B}>");
            return sb.ToString();
        }
    }
}
