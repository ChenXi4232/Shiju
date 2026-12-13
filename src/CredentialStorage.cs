using System.Security.Cryptography;
#if MACCATALYST
using Foundation;
using Security;
#endif

namespace Shiju;

internal static class CredentialStorage
{
#if MACCATALYST
    // Keychain holds only the device-bound key. A multi-account token set may exceed a
    // keychain item's size. Never replace an inaccessible key or store tokens in plaintext.
    internal const string FileName="chatgpt.keychain.enc";
    const string Service="org.shiju.desktop.oauth",Account="registration-v1";
    static byte[] GetKey(bool create)
    {
        using var query=new SecRecord(SecKind.GenericPassword){Service=Service,Account=Account};
        using var result=SecKeyChain.QueryAsRecord(query,out var code);
        if(code==SecStatusCode.Success&&result?.ValueData is NSData data&&data.Length==32)return data.ToArray();
        if(!create||code!=SecStatusCode.ItemNotFound)throw new CryptographicException("无法读取拾句的钥匙串密钥。");
        byte[] key=RandomNumberGenerator.GetBytes(32);
        try
        {
            using var keyData=NSData.FromArray(key);
            using var entry=new SecRecord(SecKind.GenericPassword){
                Service=Service,Account=Account,ValueData=keyData,Accessible=SecAccessible.WhenUnlockedThisDeviceOnly
            };
            if(SecKeyChain.Add(entry)!=SecStatusCode.Success)throw new CryptographicException("无法写入钥匙串。");
            return key;
        }
        catch{CryptographicOperations.ZeroMemory(key);throw;}
    }
    internal static byte[] Protect(byte[] clear)
    {
        byte[] key=GetKey(true);
        try
        {
            var buffer=new byte[clear.Length+28];
            RandomNumberGenerator.Fill(buffer.AsSpan(0,12));
            using var box=new AesGcm(key,16);
            box.Encrypt(buffer.AsSpan(0,12),clear,buffer.AsSpan(28),buffer.AsSpan(12,16),"org.shiju.desktop.oauth.v1"u8);
            return buffer;
        }
        finally{CryptographicOperations.ZeroMemory(key);}
    }
    internal static byte[] Unprotect(byte[] buffer)
    {
        if(buffer.Length<28)throw new CryptographicException();
        byte[] key=GetKey(false);
        try
        {
            using var box=new AesGcm(key,16);
            var clear=new byte[buffer.Length-28];
            box.Decrypt(buffer.AsSpan(0,12),buffer.AsSpan(28),buffer.AsSpan(12,16),clear,"org.shiju.desktop.oauth.v1"u8);
            return clear;
        }
        finally{CryptographicOperations.ZeroMemory(key);}
    }
#else
    // Compatible with the 1.3 and 1.4 Windows client, including its stable OAuth host ID.
    internal const string FileName="chatgpt.dpapi";
    internal static byte[] Protect(byte[] clear)=>ProtectedData.Protect(clear,null,DataProtectionScope.CurrentUser);
    internal static byte[] Unprotect(byte[] encrypted)=>ProtectedData.Unprotect(encrypted,null,DataProtectionScope.CurrentUser);
#endif
}
