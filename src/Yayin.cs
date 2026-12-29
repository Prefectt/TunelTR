// Bu dosyayi yayinla.ps1 yeniden yazar. Guncelleme kaynagi bilerek programin icine gomulur.
using System.Reflection;

[assembly: AssemblyTitle("TunelTR")]
[assembly: AssemblyProduct("TunelTR")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace TunelTR
{
    public static class Yayin
    {
        public const string Surum = "1.0.0";
        public const string Depo = "Prefectt/TunelTR";          // "kullanici/depo"
        public const string AcikAnahtar = "<RSAKeyValue><Modulus>0fRiRoUBxkmOYBkAUHZAMg/H1/YnpP7TZl8Qk4yXI2yUws2ebYeq0e2xGqGTbUTKMG3hxTQ4kS5yIaO439YAdph43KFNxypIzJVIFH6wabWie1E6TWYXVyhlyHK8MlgrRQ9WGLAeRf8Js5no6NhAxKZMWi9ruJ9qziqFl3niGi0iIeZ0zK37Luk+A1cV6YDG6B2mVbf/lENolKqytCtmeZ8rfL4Q1Dhu88rsPZEMjKipJNtMq3Ol/zOQhhMxCRUsQlf6kFExEEuXm0PPcWF9V8hRCMqzq5IicEVOamyLh7tH+CHbl3hApvY2kcCLBr8iYp7Oy8ZpAJ7Z8DKYq5XkP9Qo/kbQ4iE/hO5Kc9rEtBS/NPGZAPDKYVW5SS3R0zo+YU0N3gHfkHUHC3SPsFNFSuA540jp6OQkuW0qLS3s/AW0FifQgJ21LVcgx30z6FXzn4UkZA4tmyaq9CstQ0Eofgrk0I7piDPdxunqK6sXQVHQxQdsIVFuUQa2EHcLOkyN</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";   // RSA acik anahtar (XML)
    }
}