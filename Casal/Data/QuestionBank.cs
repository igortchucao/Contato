using Casal.Models;

namespace Casal.Data;

/// <summary>
/// Banco de perguntas do quiz de casal.
/// {T} = a pessoa a quem a pergunta se refere (modo Solo); {O} = o parceiro.
/// </summary>
public static class QuestionBank
{
    // Sobre o casal: os DOIS respondem e os DOIS votam na resposta "certa".
    public static readonly Question[] Sync =
    {
        new(QuestionMode.Sync, "história", "Onde vocês se conheceram?"),
        new(QuestionMode.Sync, "história", "Qual é a data do aniversário de namoro?"),
        new(QuestionMode.Sync, "história", "Qual foi o primeiro restaurante que foram juntos?"),
        new(QuestionMode.Sync, "história", "Onde foi o primeiro beijo?"),
        new(QuestionMode.Sync, "história", "Qual foi o primeiro filme que assistiram juntos?"),
        new(QuestionMode.Sync, "história", "Quem deu o primeiro passo?"),
        new(QuestionMode.Sync, "história", "Qual foi a primeira viagem que fizeram juntos?"),
        new(QuestionMode.Sync, "história", "Qual música representa o casal?"),
        new(QuestionMode.Sync, "rotina",   "Qual prato vocês mais pedem quando saem para comer?"),
        new(QuestionMode.Sync, "rotina",   "Qual série vocês mais gostam de assistir juntos?"),
        new(QuestionMode.Sync, "rotina",   "Quem costuma escolher o filme da noite?"),
        new(QuestionMode.Sync, "rotina",   "Qual é o programa de domingo preferido do casal?"),
        new(QuestionMode.Sync, "futuro",   "Se tivessem uma próxima filha, qual seria o nome?"),
        new(QuestionMode.Sync, "futuro",   "Se tivessem um próximo filho, qual seria o nome?"),
        new(QuestionMode.Sync, "futuro",   "Qual é o próximo lugar que vocês querem viajar juntos?"),
        new(QuestionMode.Sync, "futuro",   "Se ganhassem na loteria, qual seria a primeira compra do casal?"),
        new(QuestionMode.Sync, "futuro",   "Que animal de estimação vocês teriam (ou o próximo)?"),
        new(QuestionMode.Sync, "diversão", "Qual apelido carinhoso vocês mais usam um com o outro?"),
        new(QuestionMode.Sync, "diversão", "Qual foi a maior briga boba que já tiveram?"),
        new(QuestionMode.Sync, "diversão", "Qual data é impossível de esquecer na relação de vocês?"),
    };

    // Sobre UMA pessoa: os dois respondem, mas só {T} vota (confirma o chute do parceiro).
    public static readonly Question[] Solo =
    {
        new(QuestionMode.Solo, "gostos",   "Qual o filme favorito de {T}?"),
        new(QuestionMode.Solo, "gostos",   "Qual a comida favorita de {T}?"),
        new(QuestionMode.Solo, "gostos",   "Qual a banda ou cantor(a) favorito(a) de {T}?"),
        new(QuestionMode.Solo, "gostos",   "Qual a cor favorita de {T}?"),
        new(QuestionMode.Solo, "gostos",   "Qual a bebida favorita de {T}?"),
        new(QuestionMode.Solo, "gostos",   "Qual a sobremesa que {T} não resiste?"),
        new(QuestionMode.Solo, "gostos",   "Qual esporte ou time {T} torce/gosta?"),
        new(QuestionMode.Solo, "manias",   "Qual a maior mania de {T}?"),
        new(QuestionMode.Solo, "manias",   "O que mais irrita {T} no dia a dia?"),
        new(QuestionMode.Solo, "manias",   "Qual a maior fobia ou medo de {T}?"),
        new(QuestionMode.Solo, "manias",   "Qual comida {T} detesta?"),
        new(QuestionMode.Solo, "história", "Qual o maior sonho de {T}?"),
        new(QuestionMode.Solo, "história", "Qual foi a viagem dos sonhos de {T}?"),
        new(QuestionMode.Solo, "história", "Qual foi o melhor presente que {T} já ganhou?"),
        new(QuestionMode.Solo, "história", "Como {T} gosta de passar o dia de folga?"),
        new(QuestionMode.Solo, "história", "Qual foi a matéria que {T} mais odiava na escola?"),
        new(QuestionMode.Solo, "íntimo",   "O que faz {T} se sentir mais amado(a) por {O}?"),
        new(QuestionMode.Solo, "íntimo",   "Qual pequeno gesto de {O} deixa {T} feliz?"),
        new(QuestionMode.Solo, "íntimo",   "Qual foi o momento em que {T} percebeu que amava {O}?"),
        new(QuestionMode.Solo, "íntimo",   "O que {T} mais admira em {O}?"),
    };
}
