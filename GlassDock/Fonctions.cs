using System.Diagnostics;
using System.IO;

namespace GlassDock;

// Gestionnaire des fonctions du dock.
// Chaque fichier du dossier « Fonction » est une fonction du dock (aperçus, dossiers, icônes masquées, flou, menus…).
// Quand l'une d'elles plante, le gestionnaire retrouve de quel fichier vient l'erreur, garde le dock ouvert et relance
// seulement cette fonction-là, une par une. Si la même fonction replante 3 fois en 30 s, il laisse le gardien habituel
// relancer tout le dock. Tout est noté dans fonctions.log (à côté de preferences.json).
// Le cœur (fichiers à la racine du projet) n'est pas relançable seul : une panne là relance tout le dock, comme avant.
internal static class Fonctions {
 sealed class Fonction {
  public required string Nom;public required string[] Fichiers;public required Action Relancer;
  public readonly List<long> Pannes=new();
 }
 static readonly List<Fonction> liste=new();

 // Déclare une fonction : son nom, comment la relancer, et ses fichiers dans le dossier « Fonction ».
 internal static void Declarer(string nom,Action relancer,params string[] fichiers)=>liste.Add(new Fonction {Nom=nom,Relancer=relancer,Fichiers=fichiers});
 internal static void Pret()=>Stall.Note("fonctions.log",$"gestionnaire prêt : {liste.Count} fonctions, {liste.Sum(fonction=>fonction.Fichiers.Length)} fichiers");

 // Une erreur est arrivée. Renvoie true si elle vient d'une fonction connue et que celle-ci a été relancée : le dock continue.
 internal static bool Gerer(Exception erreur) {
  var (fonction,fichier)=Trouver(erreur);
  if(fonction is null)return false;
  var detail=$"{erreur.GetType().Name} : {erreur.Message} ({fichier})";
  var maintenant=Environment.TickCount64;
  fonction.Pannes.RemoveAll(moment=>maintenant-moment>30000);fonction.Pannes.Add(maintenant);
  if(fonction.Pannes.Count>=3) {
   Stall.Note("fonctions.log",$"{fonction.Nom} : 3 pannes en 30 s, relance complète du dock · {detail}");
   return false;
  }
  try {fonction.Relancer();}
  catch(Exception echec) {
   Stall.Note("fonctions.log",$"{fonction.Nom} : relance impossible ({echec.Message}), relance complète du dock · {detail}");
   return false;
  }
  Stall.Note("fonctions.log",$"{fonction.Nom} : relancée · {detail}");
  return true;
 }

 // La fonction en cause : le premier fichier du dossier « Fonction » rencontré en remontant l'erreur.
 static (Fonction?,string) Trouver(Exception erreur) {
  for(var cause=erreur;cause is not null;cause=cause.InnerException) {
   foreach(var etape in new StackTrace(cause,true).GetFrames()) {
    var chemin=etape.GetFileName();
    if(string.IsNullOrEmpty(chemin))continue;
    var fichier=Path.GetFileName(chemin.Replace('/','\\'));
    var fonction=liste.FirstOrDefault(candidate=>candidate.Fichiers.Contains(fichier,StringComparer.OrdinalIgnoreCase));
    if(fonction is not null)return (fonction,fichier+" ligne "+etape.GetFileLineNumber());
   }
  }
  return (null,"");
 }
}
