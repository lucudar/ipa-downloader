using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MonoIPA {
    // An extra account gets its own ipatool home. A switch only changes the selected
    // profile identifier. The default profile belongs to the original installation.
    sealed partial class Backend {
        const string DefaultKey="default";
        static readonly string Profiles=Program.At("Accounts");
        static string Selected=>Path.Combine(Profiles,"selected");
        string activeKey=DefaultKey, pendingKey;
        readonly Dictionary<string,Dictionary<string,object>> identities=new Dictionary<string,Dictionary<string,object>>();
        static bool HasProfile(string key) {
            var root=key==DefaultKey?Environment.GetEnvironmentVariable("USERPROFILE"):Path.Combine(Profiles,key);
            return File.Exists(Path.Combine(root,".ipatool","account"));
        }
        static Dictionary<string,object> Identity(string key) {
            if(!HasProfile(key))return null;
            var data=(Dictionary<string,object>)RunWorker(new Request{action="accountInfo"},key);
            if(!Equals(data["signed"],true))return null;
            data["key"]=key;
            return data;
        }
        object State(){
            identities.TryGetValue(activeKey,out var current);
            return new {signed=current!=null,key=activeKey,email=current?["email"],storefront=current?["storefront"],accounts=identities.Values.ToArray()};
        }
        void SelectAccount(string key){
            Directory.CreateDirectory(Profiles);
            var tmp=Selected+".new";
            File.WriteAllText(tmp,key);
            if(File.Exists(Selected))File.Replace(tmp,Selected,null);else File.Move(tmp,Selected);
            activeKey=key;
        }
        object ReadAccounts(){
            var keys=new List<string>{DefaultKey};
            if(Directory.Exists(Profiles)){
                keys.AddRange(Directory.GetDirectories(Profiles).Select(Path.GetFileName).Where(key=>Guid.TryParseExact(key,"N",out _) && File.Exists(Path.Combine(Profiles,key,"added"))));
            }
            var next=new Dictionary<string,Dictionary<string,object>>();
            foreach(var key in keys){
                var record=Identity(key);
                if(record!=null)next.Add(key,record);
            }
            identities.Clear();foreach(var pair in next)identities.Add(pair.Key,pair.Value);
            var saved=File.Exists(Selected)?File.ReadAllText(Selected):DefaultKey;
            activeKey=identities.ContainsKey(saved)?saved:identities.Keys.FirstOrDefault()??DefaultKey;
            return State();
        }
        string NewProfile(string address){
            if(identities.Values.Any(a=>string.Equals(a["email"] as string,address,StringComparison.OrdinalIgnoreCase)))
                throw new Exception("Этот аккаунт уже добавлен. Выберите его в списке.");
            return HasProfile(DefaultKey) || identities.Count>0 ? Guid.NewGuid().ToString("N"):DefaultKey;
        }
        object CommitAccount(string key,Dictionary<string,object> record){
            if(record==null)throw new Exception("Не удалось проверить новый аккаунт. Повторите вход.");
            if(key!=DefaultKey)File.WriteAllText(Path.Combine(Profiles,key,"added"),"");
            SelectAccount(key);identities[key]=record;
            return State();
        }
        object SwitchAccount(string key){
            if(key==null || !identities.ContainsKey(key))throw new Exception("Выберите аккаунт из списка.");
            return CommitAccount(key,Identity(key));
        }
        object SignOut(){
            RunWorker(new Request{action="logout"},activeKey);
            identities.Remove(activeKey);
            if(activeKey!=DefaultKey)File.Delete(Path.Combine(Profiles,activeKey,"added"));
            SelectAccount(identities.Keys.FirstOrDefault()??DefaultKey);
            return State();
        }
    }
}
