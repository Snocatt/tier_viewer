// Makes the Tier Player feedback form in your Google account.
// Use: open https://script.new, replace everything there with this text, press Run.
// The form asks for no sign-in and collects no e-mail addresses. Run it once: each run makes another form.
function makeFeedbackForm() {
  var form = FormApp.create('Tier Player 의견 보내기 / Feedback');
  form.setDescription(
    '버그, 불편한 점, 바라는 기능을 한국어나 영어로 편하게 적어 주세요. 로그인은 필요 없고, 답변은 개발자만 봅니다. ' +
    '파일 이름이나 폴더 경로처럼 알리고 싶지 않은 내용은 빼 주세요.\n\n' +
    'Tell us about bugs, annoyances or features you would like, in Korean or English. No sign-in needed; only the developer reads the answers. ' +
    'Please leave out anything private, such as file names or folder paths.');
  form.setCollectEmail(false);
  form.setLimitOneResponsePerUser(false);
  form.setAllowResponseEdits(false);
  form.setPublishingSummary(false);
  form.setConfirmationMessage('고맙습니다! 잘 읽어 보겠습니다.\nThank you! Your feedback was sent.');

  form.addMultipleChoiceItem()
    .setTitle('어떤 이야기인가요? / What is it about?')
    .setChoiceValues(['버그·문제 / Bug or problem', '기능 제안 / Feature idea', '그 밖의 의견 / Something else'])
    .setRequired(true);
  form.addParagraphTextItem()
    .setTitle('내용 / Your message')
    .setHelpText('버그라면 무엇을 하던 중이었는지도 적어 주세요. / For a bug, also say what you were doing.')
    .setRequired(true);
  form.addTextItem()
    .setTitle('버전 (선택) / Version (optional)')
    .setHelpText('도움말 → Tier Player 정보 / Help → About Tier Player');
  form.addTextItem()
    .setTitle('답장받을 연락처 (선택) / Contact for a reply (optional)')
    .setHelpText('답장이 필요할 때만 적어 주세요. / Only if you would like an answer.');

  Logger.log('Link for users: ' + form.getPublishedUrl());
  Logger.log('Edit and read answers: ' + form.getEditUrl());
}
